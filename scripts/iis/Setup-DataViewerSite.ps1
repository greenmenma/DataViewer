#Requires -Version 5.1
<#
.SYNOPSIS
    IIS のサイトの下に、データビュアーを発行するための場所を準備する。
.DESCRIPTION
    アプリケーションプール、アプリケーション、データの置き場所、認証の設定を行う。
    何度実行しても同じ結果になる。サーバー上で、管理者として実行する。
.EXAMPLE
    .\Setup-DataViewerSite.ps1 -SubPath DataViewer -WhatIf
    実際には変更せず、行う内容だけを表示する。
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidatePattern('^[A-Za-z0-9_-]+$')]
    [string]$SubPath = 'DataViewer',

    [ValidateNotNullOrEmpty()]
    [string]$SiteName = 'Default Web Site',

    # 発行後に appsettings.local.json で選ぶ認証方式と合わせる
    [ValidateSet('Windows', 'EntraId')]
    [string]$Authentication = 'Windows'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$poolName = "DataViewer-$SubPath"
$dataDirectory = Join-Path $env:ProgramData "DataViewer\$SubPath"

function Assert-Prerequisite {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal $identity
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw '管理者として実行してください。PowerShell を右クリックし、「管理者として実行」を選びます。'
    }

    if (-not (Get-Module -ListAvailable -Name WebAdministration)) {
        throw 'IIS の管理機能がありません。サーバーマネージャーで「IIS 管理スクリプトおよびツール」を追加してください。'
    }
    Import-Module WebAdministration

    if (-not (Get-WebGlobalModule | Where-Object { $_.Name -eq 'AspNetCoreModuleV2' })) {
        throw '.NET 11 Hosting Bundle がありません。インストールした後、iisreset を実行してください。'
    }

    $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (-not (Test-Path $dotnet) -or -not (& $dotnet --list-runtimes | Where-Object { $_ -like 'Microsoft.AspNetCore.App 11.*' })) {
        throw 'ASP.NET Core 11 のランタイムがありません。.NET 11 Hosting Bundle をインストールしてください。'
    }

    if ($Authentication -eq 'Windows' -and
        -not (Get-WebGlobalModule | Where-Object { $_.Name -eq 'WindowsAuthenticationModule' })) {
        throw 'IIS の Windows 認証がありません。サーバーマネージャーで「Web サーバー > セキュリティ > Windows 認証」を追加してください。'
    }
}

function Set-ApplicationPool {
    $path = "IIS:\AppPools\$poolName"
    if (-not (Test-Path $path)) {
        if (-not $PSCmdlet.ShouldProcess($poolName, 'アプリケーションプールを作る')) { return }
        New-WebAppPool -Name $poolName | Out-Null
    }
    if ($PSCmdlet.ShouldProcess($poolName, 'マネージドコードなし、専用の ID で動かす設定にする')) {
        Set-ItemProperty $path -Name managedRuntimeVersion -Value ''
        Set-ItemProperty $path -Name processModel.identityType -Value ApplicationPoolIdentity
    }
}

function Set-Application {
    # 別のアプリケーションとの重なりは、何かを変える前に確認している
    if ($existing) { return }

    $physicalPath = Join-Path ([Environment]::ExpandEnvironmentVariables($site.physicalPath)) $SubPath
    if ($PSCmdlet.ShouldProcess("$SiteName/$SubPath", "アプリケーションを作る（場所：$physicalPath）")) {
        New-Item -ItemType Directory -Path $physicalPath -Force | Out-Null
        New-WebApplication -Site $SiteName -Name $SubPath -PhysicalPath $physicalPath -ApplicationPool $poolName | Out-Null
    }
}

function Set-DataDirectory {
    if (-not $PSCmdlet.ShouldProcess($dataDirectory, "データの置き場所を作り、$poolName だけが変更できるようにする")) { return }

    New-Item -ItemType Directory -Path $dataDirectory -Force | Out-Null
    # ProgramData の権限を引き継ぐと一般ユーザーも読めるため、引き継ぎを切る
    # S-1-5-18 は SYSTEM、S-1-5-32-544 は Administrators（日本語版でも名前に左右されない）
    # プールを作った直後は、専用の ID をまだ使えないことがあるため、少し待ってやり直す
    foreach ($attempt in 1..5) {
        & icacls.exe $dataDirectory /inheritance:r /grant:r `
            '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' "IIS AppPool\${poolName}:(OI)(CI)M" | Out-Null
        if ($LASTEXITCODE -eq 0) { return }
        Start-Sleep -Seconds 2
    }
    throw "データの置き場所に権限を付けられません：$dataDirectory。少し待って、もう一度実行してください。"
}

function Set-AuthenticationMode {
    $useWindows = $Authentication -eq 'Windows'
    foreach ($item in @(
            @{ Name = 'windowsAuthentication'; Enabled = $useWindows },
            @{ Name = 'anonymousAuthentication'; Enabled = -not $useWindows })) {
        if ($PSCmdlet.ShouldProcess("$SiteName/$SubPath", "$($item.Name) を $($item.Enabled) にする")) {
            Set-WebConfigurationProperty -PSPath 'IIS:\' -Location "$SiteName/$SubPath" `
                -Filter "/system.webServer/security/authentication/$($item.Name)" -Name enabled -Value $item.Enabled
        }
    }
}

Assert-Prerequisite

$site = Get-Website | Where-Object { $_.Name -eq $SiteName }
if (-not $site) {
    throw "IIS にサイト「$SiteName」がありません。-SiteName で名前を指定してください。"
}
$existing = Get-WebApplication -Site $SiteName | Where-Object { $_.Path -eq "/$SubPath" }
if ($existing -and $existing.applicationPool -ne $poolName) {
    throw "「$SiteName/$SubPath」は、別のアプリケーション（プール：$($existing.applicationPool)）が使っています。-SubPath で別の名前を指定してください。何も変更していません。"
}

# 1 つのプールで 2 つのアプリケーションは動かせず、データの置き場所も重なる
$sharing = Get-WebApplication | Where-Object {
    $_.applicationPool -eq $poolName -and
    -not ($_.Path -eq "/$SubPath" -and $_.ItemXPath.Contains("@name='$SiteName'"))
}
if ($sharing) {
    throw "プール「$poolName」は、ほかのサイトのアプリケーションが使っています。-SubPath で別の名前を指定してください。何も変更していません。"
}

Set-ApplicationPool
Set-Application
Set-DataDirectory
Set-AuthenticationMode

if (-not $WhatIfPreference) {
    Write-Host '準備が終わりました。'
    Write-Host "  発行先        : $SiteName/$SubPath"
    Write-Host "  データの場所  : $dataDirectory"
    Write-Host "  次の作業      : 上の場所に appsettings.local.json を作り、最初の管理者を指定してください。"
}
