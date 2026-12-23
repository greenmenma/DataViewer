import { useContext, useId } from 'react';
import { FieldErrorsContext } from '../../../ui/Field';
import {
  GANTT_COLORS,
  GANTT_MAX_ITEMS,
  GANTT_MAX_RULES,
  GANTT_SHAPES,
  ganttOf,
  isDateType,
  type GanttBar,
  type GanttColor,
  type GanttColorRule,
  type GanttMilestone,
  type GanttShape,
  type GanttUnit,
  type ScreenGantt,
} from './screenTypes';
import type { ScreenTabProps } from './SourceTab';

// サーバーの検査と同じ文言
const NOT_DATE = '日付か日時の列を選んでください。';
const NO_COLUMN = '列を選んでください。';

const UNITS: [GanttUnit, string][] = [
  ['day', '日'],
  ['week', '週'],
  ['month', '月'],
];

interface Option {
  value: string;
  label: string;
}

/** 一覧の右側に出すガントの線とマイルストーン。 */
export function GanttSettings({ value, change }: ScreenTabProps) {
  const gantt = ganttOf(value);
  const { errors } = useContext(FieldErrorsContext);
  const columns: Option[] = value.columns.map((x) => ({ value: x.name, label: x.label || x.name }));
  const dates: Option[] = value.columns.filter((x) => isDateType(x.type)).map((x) => ({ value: x.name, label: x.label || x.name }));
  const set = (patch: Partial<ScreenGantt>) => change({ gantt: { ...gantt, ...patch } });
  const setBar = (i: number, patch: Partial<GanttBar>) => set({ bars: gantt.bars.with(i, { ...gantt.bars[i]!, ...patch }) });
  const setMilestone = (i: number, patch: Partial<GanttMilestone>) =>
    set({ milestones: gantt.milestones.with(i, { ...gantt.milestones[i]!, ...patch }) });
  const isDate = (name: string) => dates.some((x) => x.value === name);
  const isColumn = (name: string) => columns.some((x) => x.value === name);

  return (
    <section className="gantt-settings" aria-labelledby="gantt-settings-title">
      <h3 id="gantt-settings-title" className="settings-subhead">
        ガント
      </h3>
      <div className="field" data-field="gantt.enabled">
        <span className="field-label">表示</span>
        <div className="field-body">
          <label className="check">
            <input
              type="checkbox"
              aria-label="ガントを右側に表示する"
              aria-invalid={errors['gantt.enabled'] ? true : undefined}
              checked={gantt.enabled}
              onChange={(e) => set({ enabled: e.target.checked })}
            />
            右側に表示する
          </label>
          {errors['gantt.enabled'] && <p className="field-error">{errors['gantt.enabled']}</p>}
          <p className="field-hint">日付か日時の列を使って、一覧の行ごとに線とマイルストーンを描きます。</p>
        </div>
      </div>
      {gantt.enabled && (
        <>
          <fieldset className="field">
            <legend className="visually-hidden">表示単位の初期値</legend>
            <span className="field-label" aria-hidden="true">
              表示単位の初期値
            </span>
            <div className="field-body">
              <div className="checks">
                {UNITS.map(([unit, label]) => (
                  <label key={unit} className="check">
                    <input type="radio" name="gantt-settings-unit" checked={gantt.unit === unit} onChange={() => set({ unit })} />
                    {label}
                  </label>
                ))}
              </div>
              <p className="field-hint">利用者が切り替えた単位は、その人の表示設定に残ります。</p>
            </div>
          </fieldset>
          {dates.length === 0 && (
            <p className="field-error" role="note">
              日付か日時の列がありません。「列」タブで型を確かめてください。
            </p>
          )}

          <h4 className="gantt-settings-heading">線</h4>
          <p className="field-hint">開始の日から終了の日まで（終了の日を含む）の線を描きます。</p>
          {gantt.bars.map((bar, i) => {
            const field = `gantt.bars[${i}]`;
            const name = `線 ${i + 1}`;
            return (
              <div key={i} className="gantt-settings-item" role="group" aria-label={name}>
                <header className="gantt-settings-item-head">
                  <span>{name}</span>
                  <button
                    type="button"
                    className="btn btn-quiet"
                    aria-label={`${name} を削除`}
                    onClick={() => set({ bars: gantt.bars.toSpliced(i, 1) })}
                  >
                    削除
                  </button>
                </header>
                <div className="gantt-settings-row">
                  <Choice
                    label="開始"
                    name={`${name} の開始の列`}
                    field={`${field}.start`}
                    value={bar.start}
                    options={dates}
                    problem={isDate(bar.start) ? undefined : NOT_DATE}
                    onChange={(start) => setBar(i, { start })}
                  />
                  <Choice
                    label="終了"
                    name={`${name} の終了の列`}
                    field={`${field}.end`}
                    value={bar.end}
                    options={dates}
                    problem={!isDate(bar.end) ? NOT_DATE : bar.end === bar.start ? '開始と終了には別の列を選んでください。' : undefined}
                    onChange={(end) => setBar(i, { end })}
                  />
                  <Choice
                    label="ラベル"
                    name={`${name} のラベルの列`}
                    field={`${field}.label`}
                    value={bar.label ?? ''}
                    options={columns}
                    empty="なし"
                    problem={bar.label === null || isColumn(bar.label) ? undefined : NO_COLUMN}
                    onChange={(label) => setBar(i, { label: label || null })}
                  />
                  <ColorChoice label="色" name={`${name} の色`} field={`${field}.color`} value={bar.color} onChange={(color) => setBar(i, { color })} />
                </div>
                <ColorRules
                  field={field}
                  rules={bar.colorRules}
                  columns={columns}
                  onChange={(colorRules) => setBar(i, { colorRules })}
                />
              </div>
            );
          })}
          <Adder
            field="gantt.bars"
            label="線を追加"
            count={gantt.bars.length}
            max={GANTT_MAX_ITEMS}
            full={`線は ${GANTT_MAX_ITEMS} 個までです。`}
            disabled={dates.length === 0}
            onAdd={() =>
              set({
                bars: [
                  ...gantt.bars,
                  { start: dates[0]!.value, end: dates[1]?.value ?? '', label: null, color: 'green', colorRules: [] },
                ],
              })
            }
          />

          <h4 className="gantt-settings-heading">マイルストーン</h4>
          <p className="field-hint">納期など、日付の列の日に印を置きます。</p>
          {gantt.milestones.map((milestone, i) => {
            const field = `gantt.milestones[${i}]`;
            const name = `マイルストーン ${i + 1}`;
            return (
              <div key={i} className="gantt-settings-item" role="group" aria-label={name}>
                <header className="gantt-settings-item-head">
                  <span>{name}</span>
                  <button
                    type="button"
                    className="btn btn-quiet"
                    aria-label={`${name} を削除`}
                    onClick={() => set({ milestones: gantt.milestones.toSpliced(i, 1) })}
                  >
                    削除
                  </button>
                </header>
                <div className="gantt-settings-row">
                  <Choice
                    label="日付"
                    name={`${name} の日付の列`}
                    field={`${field}.date`}
                    value={milestone.date}
                    options={dates}
                    problem={isDate(milestone.date) ? undefined : NOT_DATE}
                    onChange={(date) => setMilestone(i, { date })}
                  />
                  <Choice
                    label="形"
                    name={`${name} の形`}
                    field={`${field}.shape`}
                    value={milestone.shape}
                    options={GANTT_SHAPES}
                    empty={null}
                    onChange={(shape) => setMilestone(i, { shape: shape as GanttShape })}
                  />
                  <ColorChoice
                    label="色"
                    name={`${name} の色`}
                    field={`${field}.color`}
                    value={milestone.color}
                    onChange={(color) => setMilestone(i, { color })}
                  />
                </div>
                <ColorRules
                  field={field}
                  rules={milestone.colorRules}
                  columns={columns}
                  onChange={(colorRules) => setMilestone(i, { colorRules })}
                />
              </div>
            );
          })}
          <Adder
            field="gantt.milestones"
            label="マイルストーンを追加"
            count={gantt.milestones.length}
            max={GANTT_MAX_ITEMS}
            full={`マイルストーンは ${GANTT_MAX_ITEMS} 個までです。`}
            disabled={dates.length === 0}
            onAdd={() =>
              set({ milestones: [...gantt.milestones, { date: dates[0]!.value, shape: 'diamond', color: 'orange', colorRules: [] }] })
            }
          />
        </>
      )}
    </section>
  );
}

/** 「〈列〉が〈値〉なら〈色〉」を上から並べる。最初に合ったものを使う。 */
function ColorRules({
  field,
  rules,
  columns,
  onChange,
}: {
  field: string;
  rules: GanttColorRule[];
  columns: Option[];
  onChange: (rules: GanttColorRule[]) => void;
}) {
  const set = (i: number, patch: Partial<GanttColorRule>) => onChange(rules.with(i, { ...rules[i]!, ...patch }));
  return (
    <div className="gantt-settings-rules">
      {rules.map((rule, i) => {
        const name = `色の決まり ${i + 1}`;
        return (
          <div key={i} className="gantt-settings-rule" role="group" aria-label={name}>
            <Choice
              name={`${name} の列`}
              field={`${field}.colorRules[${i}].column`}
              value={rule.column}
              options={columns}
              problem={columns.some((x) => x.value === rule.column) ? undefined : NO_COLUMN}
              onChange={(column) => set(i, { column })}
            />
            <span>が</span>
            <input
              className="input gantt-settings-value"
              aria-label={`${name} の値`}
              placeholder="（値なし）"
              value={rule.value ?? ''}
              onChange={(e) => set(i, { value: e.target.value === '' ? null : e.target.value })}
            />
            <span>なら</span>
            <ColorChoice
              name={`${name} の色`}
              field={`${field}.colorRules[${i}].color`}
              value={rule.color}
              onChange={(color) => set(i, { color })}
            />
            <button
              type="button"
              className="btn btn-quiet"
              aria-label={`${name} を先にする`}
              disabled={i === 0}
              onClick={() => onChange(rules.toSpliced(i, 1).toSpliced(i - 1, 0, rule))}
            >
              ↑
            </button>
            <button type="button" className="btn btn-quiet" aria-label={`${name} を削除`} onClick={() => onChange(rules.toSpliced(i, 1))}>
              削除
            </button>
          </div>
        );
      })}
      <Adder
        field={`${field}.colorRules`}
        label="色の決まりを追加"
        count={rules.length}
        max={GANTT_MAX_RULES}
        full={`色の決まりは ${GANTT_MAX_RULES} 個までです。`}
        quiet
        onAdd={() => onChange([...rules, { column: columns[0]?.value ?? '', value: null, color: 'gray' }])}
      />
      {rules.length > 0 && <p className="field-hint">上から順に調べ、最初に合った色を使います。値を空にすると、値がない行に合います。</p>}
    </div>
  );
}

/** 選択欄 1 つ。サーバーの検査の誤りと、画面で分かる誤りを欄の下に出す。 */
function Choice({
  label,
  name,
  field,
  value,
  options,
  empty = '列を選ぶ…',
  problem,
  onChange,
}: {
  label?: string;
  name: string;
  field: string;
  value: string;
  options: Option[];
  /** 空の選択肢の文字。null なら、今の値が選択肢にあるときは出さない。 */
  empty?: string | null;
  problem?: string;
  onChange: (value: string) => void;
}) {
  const id = useId();
  const { errors, clear } = useContext(FieldErrorsContext);
  const error = errors[field] ?? problem;
  const isKnown = options.some((x) => x.value === value);
  return (
    <div className="gantt-settings-choice" data-field={field}>
      {label && (
        <label className="gantt-settings-label" htmlFor={id}>
          {label}
        </label>
      )}
      <select
        id={id}
        className="input"
        aria-label={name}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${id}-error` : undefined}
        value={isKnown ? value : ''}
        onChange={(e) => {
          clear(field);
          onChange(e.target.value);
        }}
      >
        {(empty !== null || !isKnown) && <option value="">{empty ?? '選ぶ…'}</option>}
        {options.map((x) => (
          <option key={x.value} value={x.value}>
            {x.label}
          </option>
        ))}
      </select>
      {error && (
        <p id={`${id}-error`} className="field-error">
          {error}
        </p>
      )}
    </div>
  );
}

/** 色の選択。色見本を添え、色の名前も文字で出す。 */
function ColorChoice({
  label,
  name,
  field,
  value,
  onChange,
}: {
  label?: string;
  name: string;
  field: string;
  value: GanttColor;
  onChange: (color: GanttColor) => void;
}) {
  return (
    <div className="gantt-settings-color">
      <span className={`gantt-settings-swatch gantt-settings-${value}`} aria-hidden="true" />
      <Choice
        label={label}
        name={name}
        field={field}
        value={value}
        options={GANTT_COLORS}
        empty={null}
        problem={GANTT_COLORS.some((x) => x.value === value) ? undefined : '色を選んでください。'}
        onChange={(color) => onChange(color as GanttColor)}
      />
    </div>
  );
}

/** 追加のボタン。上限に達したら止めて理由を出す。 */
function Adder({
  field,
  label,
  count,
  max,
  full,
  disabled = false,
  quiet = false,
  onAdd,
}: {
  field: string;
  label: string;
  count: number;
  max: number;
  full: string;
  disabled?: boolean;
  quiet?: boolean;
  onAdd: () => void;
}) {
  const { errors } = useContext(FieldErrorsContext);
  return (
    <div className="gantt-settings-adder" data-field={field}>
      <button type="button" className={quiet ? 'btn btn-quiet' : 'btn'} disabled={disabled || count >= max} onClick={onAdd}>
        {label}
      </button>
      {count >= max && <span className="field-hint">{full}</span>}
      {errors[field] && <p className="field-error">{errors[field]}</p>}
    </div>
  );
}
