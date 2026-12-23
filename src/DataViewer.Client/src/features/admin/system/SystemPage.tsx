import { apiSend } from "../../../api/client";
import { Check, Field } from "../../../ui/Field";
import { Loaded } from "../../../ui/Loaded";
import { useAdminQuery } from "../shared/api";
import { SettingsForm } from "../shared/SettingsForm";
import { useVersionedForm, type Versioned } from "../shared/useVersionedForm";
import type { FieldErrors } from "../../../ui/Field";

interface SystemSettings {
  systemName: string;
  showConfidential: boolean;
  confidentialText: string;
  timeZone: string;
  printLimit: number;
  csvFormulaGuard: boolean;
  defaultPagingMode: "infinite" | "page";
  defaultPageSize: number;
  defaultTimeoutSeconds: number;
}

const MIN_PRINT_LIMIT = 100;
const MAX_PRINT_LIMIT = 20_000;
// 検索画面の欄と同じ範囲（サーバーの ScreenValidator と合わせる）
const MIN_PAGE_SIZE = 10;
const MAX_PAGE_SIZE = 500;
const MIN_TIMEOUT = 1;
const MAX_TIMEOUT = 300;

const isIn = (value: number, min: number, max: number) => value >= min && value <= max;

const validate = (value: SystemSettings): FieldErrors => ({
  ...(!isIn(value.printLimit, MIN_PRINT_LIMIT, MAX_PRINT_LIMIT) && {
    printLimit: `印刷の上限は ${MIN_PRINT_LIMIT}〜${MAX_PRINT_LIMIT.toLocaleString("ja-JP")} 行で入力してください。`,
  }),
  ...(!isIn(value.defaultPageSize, MIN_PAGE_SIZE, MAX_PAGE_SIZE) && {
    defaultPageSize: `1 ページの行数は ${MIN_PAGE_SIZE}〜${MAX_PAGE_SIZE} 行で入力してください。`,
  }),
  ...(!isIn(value.defaultTimeoutSeconds, MIN_TIMEOUT, MAX_TIMEOUT) && {
    defaultTimeoutSeconds: `制限時間は ${MIN_TIMEOUT}〜${MAX_TIMEOUT} 秒で入力してください。`,
  }),
});

/** 数字だけを残して数にする。 */
const digitsOf = (text: string, length: number) => Number(text.replace(/\D/g, "").slice(0, length));

const PATH = "settings/system";

const TIME_ZONES = Intl.supportedValuesOf("timeZone");

export function SystemPage() {
  return (
    <Loaded query={useAdminQuery<Versioned<SystemSettings>>(PATH)}>
      {(source) => <Editor source={source} />}
    </Loaded>
  );
}

function Editor({ source }: { source: Versioned<SystemSettings> }) {
  const form = useVersionedForm({
    source,
    validate,
    save: async (value, version) => {
      const saved = await apiSend<{ version: number }>(
        "PUT",
        `api/admin/${PATH}`,
        { value, version },
      );
      return { value, version: saved.version };
    },
  });
  const { value, change } = form;
  return (
    <SettingsForm form={form} title="システム">
      <Field
        name="systemName"
        label="システム名"
        required
        hint="ヘッダとブラウザーのタブに表示します。"
      >
        <input
          className="input input-long"
          maxLength={100}
          value={value.systemName}
          onChange={(e) => change({ systemName: e.target.value })}
        />
      </Field>
      <div className="field">
        <div className="field-label">機密表示</div>
        <Check
          label="ヘッダの右側に表示する"
          checked={value.showConfidential}
          onChange={(showConfidential) => change({ showConfidential })}
        />
      </div>
      <Field
        name="confidentialText"
        label="機密表示の文字"
        required={value.showConfidential}
      >
        <input
          className="input"
          maxLength={50}
          value={value.confidentialText}
          onChange={(e) => change({ confidentialText: e.target.value })}
        />
      </Field>
      <Field
        name="timeZone"
        label="地域"
        required
        hint="「今日」や「今週」の条件と、時差のある日時の表示に使います。"
      >
        <select
          className="input"
          value={value.timeZone}
          onChange={(e) => change({ timeZone: e.target.value })}
        >
          {(TIME_ZONES.includes(value.timeZone)
            ? TIME_ZONES
            : [value.timeZone, ...TIME_ZONES]
          ).map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
      </Field>
      <Field
        name="printLimit"
        label="印刷の上限"
        required
        hint="行数で入力します（100〜20,000）。これより多い行は印刷できません。絞り込みを促します。"
      >
        <input
          className="input input-short"
          inputMode="numeric"
          value={value.printLimit ? String(value.printLimit) : ""}
          onChange={(e) => change({ printLimit: digitsOf(e.target.value, 6) })}
        />
      </Field>
      <div className="field">
        <div className="field-label">CSV の数式対策</div>
        <Check
          label="「=」などで始まる値を、表計算ソフトで数式として動かないようにする"
          checked={value.csvFormulaGuard}
          onChange={(csvFormulaGuard) => change({ csvFormulaGuard })}
        />
      </div>
      <h3 className="settings-subhead">新しい検索画面の既定</h3>
      <p className="settings-lead">
        検索画面を追加したときの初めの値です。作った後の検索画面は、それぞれの設定で変えられます。
      </p>
      <Field name="defaultPagingMode" label="続きの表示">
        <select
          className="input"
          value={value.defaultPagingMode}
          onChange={(e) =>
            change({
              defaultPagingMode: e.target.value as SystemSettings["defaultPagingMode"],
            })
          }
        >
          <option value="infinite">スクロールで続きを読む</option>
          <option value="page">ページを切り替える</option>
        </select>
      </Field>
      <Field
        name="defaultPageSize"
        label="1 ページの行数"
        required
        hint={`${MIN_PAGE_SIZE}〜${MAX_PAGE_SIZE} 行。ページを切り替えるときに使います。`}
      >
        <input
          className="input input-short"
          inputMode="numeric"
          value={value.defaultPageSize ? String(value.defaultPageSize) : ""}
          onChange={(e) => change({ defaultPageSize: digitsOf(e.target.value, 4) })}
        />
      </Field>
      <Field
        name="defaultTimeoutSeconds"
        label="制限時間（秒）"
        required
        hint={`${MIN_TIMEOUT}〜${MAX_TIMEOUT} 秒。超えると検索を止めて、条件を絞るよう案内します。`}
      >
        <input
          className="input input-short"
          inputMode="numeric"
          value={value.defaultTimeoutSeconds ? String(value.defaultTimeoutSeconds) : ""}
          onChange={(e) => change({ defaultTimeoutSeconds: digitsOf(e.target.value, 4) })}
        />
      </Field>
    </SettingsForm>
  );
}
