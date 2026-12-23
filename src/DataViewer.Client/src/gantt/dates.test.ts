import { dayOf, isWeekend, rangeOf, shiftDate, textOfDay, ticksOf } from './dates';

it('日付の文字と日数を行き来できる', () => {
  expect(dayOf('1970-01-01')).toBe(0);
  expect(textOfDay(0)).toBe('1970-01-01');
  expect(textOfDay(dayOf('2028-02-29')!)).toBe('2028-02-29');
  expect(textOfDay(dayOf('2026-12-31')! + 1)).toBe('2027-01-01');
  expect(dayOf('2026-12-23T09:30:00')).toBe(dayOf('2026-12-23'));
  // 1970-01-01 は木曜
  expect([0, 1, 2, 3].map(isWeekend)).toEqual([false, false, true, true]);
});

it('日時の列は時刻と時差を保ったまま日付だけ動かす', () => {
  expect(shiftDate('2026-01-31T09:30:00+09:00', 1)).toBe('2026-02-01T09:30:00+09:00');
  expect(shiftDate('2026-03-01', -1)).toBe('2026-02-28');
  expect(shiftDate('2026-12-30 23:59:59.5', 3)).toBe('2027-01-02 23:59:59.5');
});

it('形の違う値は日付として扱わない', () => {
  for (const text of [null, undefined, '', '2026/12/01', '2026-13-01', '2026-02-30', 'abc', '20261201']) {
    expect(dayOf(text)).toBeNull();
  }
});

it('表示期間は前後7日を加え、未保存の値も含める', () => {
  const today = dayOf('2026-12-23')!;
  expect(rangeOf({ min: '2026-12-01', max: '2027-01-03' }, [], today)).toEqual({
    start: dayOf('2026-11-24'),
    end: dayOf('2027-01-10'),
  });
  // 未保存の値が範囲の外にあれば広げる
  expect(rangeOf({ min: '2026-12-01', max: '2026-12-10' }, [dayOf('2027-02-01')!, dayOf('2026-11-01')!], today)).toEqual({
    start: dayOf('2026-10-25'),
    end: dayOf('2027-02-08'),
  });
  expect(rangeOf(null, [dayOf('2026-12-01')!], today)).toEqual({ start: dayOf('2026-11-24'), end: dayOf('2026-12-08') });
});

it('「未定」の印のような遠い日付があっても、表示期間は今日の前後10年までにする', () => {
  const today = dayOf('2026-12-23')!;
  expect(rangeOf({ min: '1900-01-01', max: '9999-12-31' }, [], today)).toEqual({ start: today - 3660, end: today + 3660 });
  expect(rangeOf({ min: '2026-12-01', max: '2026-12-10' }, [dayOf('9999-12-31')!], today)).toEqual({
    start: dayOf('2026-11-24'),
    end: today + 3660,
  });
});

it('日付がなければ今日の前7日から後30日', () => {
  const today = dayOf('2026-12-23')!;
  expect(rangeOf(null, [], today)).toEqual({ start: today - 7, end: today + 30 });
});

it('見出しの目盛りは見えている範囲だけ返す', () => {
  const range = { start: dayOf('2020-01-01')!, end: dayOf('2029-12-31')! };
  const from = dayOf('2026-12-01')!;
  const { upper, lower } = ticksOf(range, 'day', from, from + 40);

  expect(lower.length).toBeLessThanOrEqual(42);
  expect(lower[0]).toEqual({ day: from, label: '1' });
  expect(upper.map((x) => x.label)).toEqual(['2026年12月', '2027年1月']);
  // 範囲の外は返さない
  expect(ticksOf({ start: from, end: from + 3 }, 'day', from - 10, from + 10).lower.map((x) => x.day)).toEqual([from, from + 1, from + 2, from + 3]);
  // 月の単位では、上段は年、下段は月
  const month = ticksOf(range, 'month', dayOf('2026-11-15')!, dayOf('2027-02-10')!);
  expect(month.upper.map((x) => x.label)).toEqual(['2026年', '2027年']);
  expect(month.lower.map((x) => x.label)).toEqual(['12月', '1月', '2月']);
});

it('週の目盛りは月曜から始まる', () => {
  const range = { start: dayOf('2026-11-01')!, end: dayOf('2027-01-31')! };
  const { lower } = ticksOf(range, 'week', dayOf('2026-12-01')!, dayOf('2026-12-31')!);

  expect(lower.map((x) => textOfDay(x.day))).toEqual(['2026-12-07', '2026-12-14', '2026-12-21', '2026-12-28']);
  expect(lower[0]!.label).toBe('7');
});
