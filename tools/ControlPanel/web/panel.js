// What every page of the control panel shares: elements, calls to the panel, units and statuses.
const token = document.querySelector('meta[name=panel-token]').content;
const instance = document.querySelector('meta[name=panel-instance]').content;
export const $ = id => document.getElementById(id);

// Everything that comes from a server goes through text nodes.
export function el(tag, options = {}, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(options)) {
    if (value === null || value === undefined || value === false) continue;
    if (key === 'class') node.className = value;
    else if (key.startsWith('on')) node.addEventListener(key.slice(2), value);
    else node.setAttribute(key, value === true ? '' : value);
  }
  node.append(...children.flat(Infinity).filter(c => c !== null && c !== undefined && c !== '').map(c => c instanceof Node ? c : String(c)));
  return node;
}
export function svg(tag, attributes = {}, ...children) {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, value);
  node.append(...children.filter(c => c !== null && c !== undefined).map(c => c instanceof Node ? c : String(c)));
  return node;
}
export const table = (heads, rows, name) => el('table', { 'aria-label': name },
  el('thead', {}, el('tr', {}, heads.map(h => el('th', { scope: 'col', class: h.number ? 'number' : null }, h.name ?? h)))), el('tbody', {}, rows));

const statuses = { good: ['✓', '--good'], warning: ['!', '--warning'], critical: ['✕', '--critical'], none: ['·', '--muted'] };
export function status(kind, text) {
  const [icon, color] = statuses[kind];
  return el('span', { class: 'status' }, el('i', { style: `color:var(${color})`, 'aria-hidden': 'true' }, icon), text);
}

export class Refusal extends Error {
  constructor(code, text) { super(text); this.code = code; }
}
// A lost panel and a refusal read the same everywhere.
async function call(path, options) {
  let answer;
  try { answer = await fetch(path, options); }
  catch { throw new Refusal(0, 'The control panel is closed. Start it with ./tools/ControlPanel.ps1.'); }
  // The page of a panel that was started again has an old token, and perhaps old code.
  if (answer.headers.get('X-Panel-Instance') !== instance) {
    location.reload();
    throw new Refusal(answer.status, 'The control panel was started again.');
  }
  if (!answer.ok) throw new Refusal(answer.status, await answer.text() || `The control panel answered ${answer.status}.`);
  return answer;
}
export const get = async path => (await call(path)).json();
export async function post(path, body) {
  const answer = await call(path, { method: 'POST', headers: { 'X-Panel-Token': token, ...(body ? { 'Content-Type': 'application/json' } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await answer.text();
  return text ? JSON.parse(text) : null;
}
// Asks again a while after each answer, and not at all while nobody sees the page.
export function every(seconds, work) {
  let timer;
  const run = async () => {
    clearTimeout(timer);
    if (!document.hidden) await work();
    clearTimeout(timer);
    timer = setTimeout(run, seconds * 1000);
  };
  document.addEventListener('visibilitychange', () => { if (!document.hidden) run(); });
  run();
  return run;
}

const plain = digits => new Intl.NumberFormat('en', { maximumFractionDigits: digits });
const scaled = (value, unit, steps) => {
  const index = Math.max(0, steps.findLastIndex(([size]) => Math.abs(value) >= size));
  const [size, name] = steps[index];
  return `${plain(Math.abs(value / size) < 10 ? 2 : 1).format(value / size)} ${name}${unit}`;
};
const bytes = [[1, 'B'], [1e3, 'kB'], [1e6, 'MB'], [1e9, 'GB'], [1e12, 'TB']];
const counts = { reqps: ' req/s', ops: '/s', pps: ' p/s' };
// The units of Grafana that the dashboards use.
export function format(value, unit, decimals) {
  if (value === null || value === undefined) return '-';
  const digits = decimals ?? (Math.abs(value) < 1 ? 3 : Math.abs(value) < 100 ? 2 : 0);
  if (unit === 'Bps') return scaled(value, '/s', bytes);
  if (unit === 'bytes') return scaled(value, '', bytes);
  if (unit === 's' && Math.abs(value) < 1) return format(value * 1000, 'ms', decimals);
  if (unit === 's') return value >= 7200 ? `${plain(1).format(value / 3600)} h` : value >= 120 ? `${plain(1).format(value / 60)} min` : `${plain(digits).format(value)} s`;
  if (unit === 'ms') return `${plain(Math.abs(value) < 10 ? 2 : 1).format(value)} ms`;
  if (unit === 'percentunit') return `${plain(decimals ?? 1).format(value * 100)}%`;
  if (unit === 'bool') return value ? 'Yes' : 'No';
  return plain(digits).format(value) + (counts[unit] ?? '');
}
