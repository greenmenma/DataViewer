import { useEffect, useRef, useState } from "react";
import { Navigate, useNavigate, useParams } from "react-router";
import { apiSend } from "../../../api/client";
import { Field } from "../../../ui/Field";
import { Loaded } from "../../../ui/Loaded";
import { useAdminQuery, type Item } from "../shared/api";
import { emptyGroup } from "../../../ui/filter/types";
import { EmptyItems, ItemList } from "../shared/ItemList";
import { SettingsForm } from "../shared/SettingsForm";
import { useRemove } from "../shared/useRemove";
import { useVersionedForm } from "../shared/useVersionedForm";
import type { GroupConfig, GroupRule } from "./groupTypes";
import { MembersPreview } from "./MembersPreview";
import { RULE_NAMES, RuleFields } from "./RuleFields";

const BASE = "/admin/groups";

const NEW: Item<GroupConfig> = {
  id: "",
  version: 0,
  value: { name: "", description: "", rules: [] },
};

const NEW_RULES: Record<GroupRule["kind"], () => GroupRule> = {
  sqlPerUser: () => ({ kind: "sqlPerUser", connectionId: "", sql: "" }),
  sqlList: () => ({ kind: "sqlList", connectionId: "", sql: "" }),
  attribute: () => ({ kind: "attribute", condition: emptyGroup() }),
  users: () => ({ kind: "users", userIds: [] }),
  groups: () => ({ kind: "groups", groupIds: [] }),
};

export function GroupsPage() {
  const { id } = useParams();
  return (
    <Loaded query={useAdminQuery<Item<GroupConfig>[]>("groups")}>
      {(items) => {
        const selected = id === "new" ? NEW : items.find((x) => x.id === id);
        if (!selected && items[0]) {
          return <Navigate to={`${BASE}/${items[0].id}`} replace />;
        }
        return (
          <div className="split-page">
            <ItemList
              label="グループの一覧"
              base={BASE}
              addLabel="グループを追加"
              items={items.map((x) => ({
                id: x.id,
                name: x.value.name,
                note: x.value.description,
              }))}
            />
            {selected ? (
              <Editor
                key={selected.id}
                item={selected}
                others={items.filter((x) => x.id !== selected.id)}
              />
            ) : (
              <EmptyItems
                title="グループがまだありません"
                body="所属や役職などでユーザーをまとめると、権限をまとめて設定できます。"
              />
            )}
          </div>
        );
      }}
    </Loaded>
  );
}

function Editor({
  item,
  others,
}: {
  item: Item<GroupConfig>;
  others: Item<GroupConfig>[];
}) {
  const navigate = useNavigate();
  const remove = useRemove();
  const form = useVersionedForm<GroupConfig>({
    source: item,
    isNew: !item.id,
    save: (value, version, isConfirmed) =>
      item.id
        ? apiSend<Item<GroupConfig>>(
            "PUT",
            `api/admin/groups/${item.id}${isConfirmed ? "?confirmed=true" : ""}`,
            { value, version },
          )
        : apiSend<Item<GroupConfig>>("POST", "api/admin/groups", { value }),
    onSaved: ({ id }) => {
      if (!item.id) {
        void navigate(`${BASE}/${id}`);
      }
    },
  });
  const { value, change } = form;
  const setRules = (rules: GroupRule[]) => change({ rules });
  // 決め方を追加したら、増えた決め方の最初の欄に移る（ボタンは下にあり、増えた欄は上に出る）
  const [added, setAdded] = useState<number>();
  const rulesRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (added === undefined) {
      return;
    }
    rulesRef.current
      ?.querySelectorAll<HTMLElement>("section.panel")
      [added]?.querySelector<HTMLElement>("input, select, textarea")
      ?.focus();
    setAdded(undefined);
  }, [added]);

  return (
    <SettingsForm
      form={form}
      title={item.id ? item.value.name : "新しいグループ"}
      actions={
        item.id && (
          <button
            type="button"
            className="btn"
            onClick={() =>
              void remove({
                path: `api/admin/groups/${item.id}?version=${item.version}`,
                name: item.value.name,
                onRemoved: () => void navigate(BASE),
              })
            }
          >
            削除
          </button>
        )
      }
    >
      <Field name="name" label="名前" required>
        <input
          className="input"
          maxLength={100}
          value={value.name}
          onChange={(e) => change({ name: e.target.value })}
        />
      </Field>
      <Field name="description" label="説明">
        <input
          className="input input-long"
          maxLength={200}
          value={value.description}
          onChange={(e) => change({ description: e.target.value })}
        />
      </Field>
      <h3 className="settings-subhead">所属の決め方</h3>
      <p className="settings-lead">
        {value.rules.length === 0
          ? "決め方を追加するまで、誰も所属しません。"
          : "複数あるときは、どれか 1 つに当てはまれば所属します。"}
      </p>
      <div ref={rulesRef}>
        {value.rules.map((rule, i) => (
          <section
            key={`${i}:${rule.kind}`}
            className="panel"
            role="group"
            aria-label={`決め方 ${i + 1}：${RULE_NAMES[rule.kind]}`}
          >
            <header>
              <h3>{RULE_NAMES[rule.kind]}</h3>
              <button
                type="button"
                className="btn btn-quiet"
                onClick={() => setRules(value.rules.toSpliced(i, 1))}
              >
                この決め方を削除
              </button>
            </header>
            <RuleFields
              name={`rules[${i}]`}
              rule={rule}
              groups={others}
              onChange={(next) => setRules(value.rules.with(i, next))}
            />
          </section>
        ))}
      </div>
      <div className="rule-adder" role="group" aria-label="決め方を追加">
        <span>決め方を追加</span>
        {(Object.keys(NEW_RULES) as GroupRule["kind"][]).map((kind) => (
          <button
            key={kind}
            type="button"
            className="btn"
            onClick={() => {
              setRules([...value.rules, NEW_RULES[kind]()]);
              setAdded(value.rules.length);
            }}
          >
            {RULE_NAMES[kind]}
          </button>
        ))}
      </div>
      {value.rules.length > 0 && (
        <MembersPreview
          id={item.id || null}
          value={value}
          onError={form.fail}
        />
      )}
    </SettingsForm>
  );
}
