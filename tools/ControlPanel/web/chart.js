import { $, el, format, svg, table } from './panel.js';

const colors = 8;
const slots = new Map();
// A series keeps its color for as long as the page is open, also when another one comes or goes.
function slot(chart, name) {
  if (!slots.has(chart)) slots.set(chart, new Map());
  const taken = slots.get(chart);
  if (!taken.has(name)) taken.set(name, taken.size % colors);
  return `var(--series-${taken.get(name) + 1})`;
}
const known = list => list.filter(v => v !== null);
const last = values => values.findLast(v => v !== null) ?? null;
const clock = (seconds, days) => new Date(seconds * 1000).toLocaleString([], { ...(days ? { month: 'short', day: 'numeric' } : {}), hour: '2-digit', minute: '2-digit', ...(days ? {} : { second: '2-digit' }) });

function ticks(low, high) {
  const span = high - low || 1;
  const step = [1, 2, 2.5, 5, 10].map(s => s * 10 ** Math.floor(Math.log10(span / 4))).find(s => span / s <= 5);
  const list = [];
  for (let v = Math.floor(low / step) * step; list.length < 2 || list.at(-1) < high; v += step) list.push(+v.toPrecision(12));
  return list;
}

// Draws the series of one dashboard panel over time, with a crosshair that reads every series.
export function timeChart(panel, { start, stepSeconds, width }) {
  const all = panel.series.filter(s => known(s.values).length);
  if (!all.length) return el('p', { class: 'muted' }, 'No data in this period.');
  const limits = all.filter(s => s.isLimit);
  const measured = all.filter(s => !s.isLimit).sort((a, b) => Math.max(...known(b.values)) - Math.max(...known(a.values)));
  const shown = measured.slice(0, colors).sort((a, b) => a.name.localeCompare(b.name, 'en', { numeric: true }))
    .map(s => ({ ...s, color: slot(panel.title, s.name) }));
  const lines = [...shown, ...limits.map(s => ({ ...s, color: 'var(--critical)' }))];
  const height = 190, left = 62, right = 10, top = 10, bottom = 22;
  const count = lines[0].values.length;
  const values = lines.flatMap(s => known(s.values));
  const y = ticks(Math.min(0, ...values), Math.max(...values));
  const sx = i => left + (width - left - right) * i / Math.max(1, count - 1);
  const sy = v => top + (height - top - bottom) * (1 - (v - y[0]) / (y.at(-1) - y[0]));
  const days = count * stepSeconds > 86400;
  const root = svg('svg', { viewBox: `0 0 ${width} ${height}`, role: 'img', 'aria-label': `${panel.title}: ${lines.map(s => `${s.name} ${format(last(s.values), panel.unit)}`).join(', ')}`, tabindex: '0' });
  for (const v of y) {
    root.append(svg('line', { x1: left, x2: width - right, y1: sy(v), y2: sy(v), stroke: v === 0 ? 'var(--axis)' : 'var(--grid)' }),
      svg('text', { x: left - 6, y: sy(v) + 4, 'text-anchor': 'end' }, format(v, panel.unit)));
  }
  const marks = Math.max(2, Math.min(5, Math.floor(width / 130)));
  for (let m = 0; m < marks; m++) {
    const i = Math.round((count - 1) * m / (marks - 1));
    root.append(svg('text', { x: sx(i), y: height - 6, 'text-anchor': m === 0 ? 'start' : m === marks - 1 ? 'end' : 'middle' }, clock(start + i * stepSeconds, days)));
  }
  const cross = svg('line', { y1: top, y2: height - bottom, stroke: 'var(--axis)', visibility: 'hidden' });
  root.append(cross);
  for (const s of lines) {
    let path = '', pen = false;
    s.values.forEach((v, i) => {
      if (v !== null) path += pen ? `L${sx(i).toFixed(1)} ${sy(v).toFixed(1)}` : `M${sx(i).toFixed(1)} ${sy(v).toFixed(1)}h0`;
      pen = v !== null;
    });
    root.append(svg('path', { d: path, fill: 'none', stroke: s.color, 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round', ...(s.isLimit ? { 'stroke-dasharray': '6 6' } : {}) }));
  }
  const tip = $('tip');
  let index = count - 1;
  function focus(i, clientX, clientY) {
    index = i;
    cross.setAttribute('x1', sx(i)); cross.setAttribute('x2', sx(i)); cross.setAttribute('visibility', 'visible');
    tip.replaceChildren(el('strong', {}, clock(start + i * stepSeconds, true)), ...lines.filter(s => s.values[i] !== null).sort((a, b) => b.values[i] - a.values[i])
      .map(s => el('div', {}, el('span', {}, el('b', { style: `background:${s.color}` }), s.name), el('span', { class: 'number' }, format(s.values[i], panel.unit)))));
    tip.hidden = false;
    const box = tip.getBoundingClientRect();
    tip.style.left = `${Math.max(8, clientX + 16 + box.width > innerWidth ? clientX - box.width - 16 : clientX + 16)}px`;
    tip.style.top = `${Math.max(8, Math.min(clientY + 12, innerHeight - box.height - 8))}px`;
  }
  const leave = () => { cross.setAttribute('visibility', 'hidden'); tip.hidden = true; };
  root.addEventListener('pointermove', e => {
    const box = root.getBoundingClientRect();
    const at = ((e.clientX - box.left) * width / box.width - left) / (width - left - right);
    focus(Math.max(0, Math.min(count - 1, Math.round(at * (count - 1)))), e.clientX, e.clientY);
  });
  root.addEventListener('pointerleave', leave);
  root.addEventListener('blur', leave);
  root.addEventListener('keydown', e => {
    const step = { ArrowLeft: -1, ArrowRight: 1 }[e.key];
    if (!step) return;
    e.preventDefault();
    const box = root.getBoundingClientRect(), next = Math.max(0, Math.min(count - 1, index + step));
    focus(next, box.left + sx(next) * box.width / width, box.top + box.height / 2);
  });
  const hidden = measured.length - shown.length;
  return el('div', {}, root,
    lines.length > 1 ? el('div', { class: 'legend' }, lines.map(s => el('span', {}, el('b', { style: `background:${s.color}` }), `${s.name} ${format(last(s.values), panel.unit)}`))) : null,
    hidden ? el('p', { class: 'muted' }, `The ${colors} highest of ${measured.length} series. The table has them all.`) : null,
    el('details', { 'data-key': panel.title }, el('summary', { class: 'muted' }, 'Table'), el('div', { class: 'scroll' }, table(['Series', ...['Now', 'Lowest', 'Highest'].map(name => ({ name, number: true }))],
      [...measured, ...limits].map(s => el('tr', {}, el('td', {}, s.name), [last(s.values), Math.min(...known(s.values)), Math.max(...known(s.values))]
        .map(v => el('td', { class: 'number' }, format(v, panel.unit))))), panel.title))));
}

const levels = { red: 'critical', orange: 'warning', yellow: 'warning', green: 'good' };
// A single number. Only the newest two steps count, so a stopped service shows no value instead of its last one.
export function stat(panel) {
  const value = last((panel.series[0]?.values ?? []).slice(-2));
  const step = value === null ? null : panel.steps.findLast(s => s.from === null || value >= s.from);
  const level = levels[step?.color];
  const text = format(value, panel.unit, panel.decimals);
  const icon = { critical: '✕', warning: '!', good: '✓' }[level];
  return el('div', { class: 'value' }, value === null ? 'No data' : text, icon ? el('span', { style: `color:var(--${level});font-size:16px;margin-left:8px`, title: { critical: 'Outside its limit', warning: 'Near its limit', good: 'Within its limit' }[level] }, icon) : null);
}
