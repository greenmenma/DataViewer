/** アプリの場所。サブフォルダーなら "/DataViewer"、直下なら "/"。 */
export function getBasePath(baseUri: string = document.baseURI): string {
  return new URL(baseUri).pathname.replace(/\/+$/, '') || '/';
}
