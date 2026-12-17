import { expect, test } from 'bun:test';
import { readFileSync } from 'node:fs';

const report = readFileSync(
  new URL('../public/reports/decision-models-2026-12-18.html', import.meta.url),
  'utf8'
);
const embedded = report.match(/<script type="application\/json" id="observations">([\s\S]*?)<\/script>/);
if (!embedded) throw new Error('Missing benchmark observations');

type Result = [string, string, number, number, string, number, number, number, number];
const data: {
  models: string[];
  cases: { id: string; gold: [number, string, number] }[];
  main: Result[];
  timeline: Result[];
  contrast: Result[];
  repeat: Result[];
} = JSON.parse(embedded[1]);

test('each benchmark input has one response per model and a reference answer', () => {
  const ids = new Set(data.cases.map(c => c.id));
  const inputs = new Map<string, number[]>();
  for (const [id, variant, model] of [...data.main, ...data.timeline, ...data.contrast, ...data.repeat]) {
    expect(ids.has(id)).toBe(true);
    const key = id + '/' + variant;
    inputs.set(key, [...(inputs.get(key) ?? []), model]);
  }
  expect(inputs.size).toBe(184);
  for (const models of inputs.values()) expect(models.sort()).toEqual([0, 1, 2, 3]);
});

test('the published scores exclude perturbations and repeated inputs', () => {
  const gold = new Map(data.cases.map(c => [c.id, c.gold]));
  const scores = (rows: Result[]) => data.models.map((_, m) =>
    rows.filter(([id, variant, model, p, choice, score]) => {
      if (model !== m || variant !== 'base') return false;
      const [binary, route, level] = gold.get(id)!;
      return Number(p >= 0.5) === binary && choice === route && Math.round(score) === level;
    }).length
  );
  expect(data.models).toEqual(['gemini-decision-2', 'gemini-decision-1', 'jev-latest', 'jev-preview']);
  expect(scores(data.main)).toEqual([48, 41, 42, 48]);
  expect(scores(data.timeline)).toEqual([24, 15, 14, 22]);
});
