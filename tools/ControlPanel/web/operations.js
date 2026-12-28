import { $, el, every, format, get, post, status, svg, table } from './panel.js';
import { stat, timeChart } from './chart.js';

const periods = [[15, '15 minutes'], [30, '30 minutes'], [60, '1 hour'], [360, '6 hours'], [1440, '24 hours'], [10080, '7 days']];
const actions = {
  'start-game': 'Start the game services', 'stop-game': 'Stop the game services', 'start-monitoring': 'Start monitoring', 'stop-monitoring': 'Stop monitoring',
  'restart-directory': 'Restart DirectoryService', 'restart-game': 'Restart GameService', 'restart-social': 'Restart SocialService'
};
const disturbing = { 'stop-game': 'Stop the game services? Everyone who plays on this computer is disconnected.', 'restart-game': 'Restart GameService? Players cannot use items or quests until it is back.',
  'restart-directory': 'Restart DirectoryService? Nobody can log in until it is back.', 'restart-social': 'Restart SocialService? Friends and private messages are gone until it is back.' };
const states = { 0: ['good', 'Ready'], 1: ['warning', 'Not ready'], 2: ['critical', 'Offline'], 3: ['none', 'Unknown'] };

let grafana = '', busy = false, asked = '';
function notice(text) {
  $('notice').hidden = !text;
  $('notice').textContent = text ?? '';
}
async function act(name) {
  if (disturbing[name] && !confirm(disturbing[name])) return;
  try { await post(`/api/operations/stack/${name}`); asked = name; notice(null); }
  catch (error) { notice(error.message); }
  readSystem();
}

const boxes = { players: [10, 180, 'Players'], directory: [330, 20, 'DirectoryService'], social: [330, 130, 'SocialService'], worker: [330, 320, 'Worlds'], game: [650, 225, 'GameService'], redis: [940, 20, 'Redis'], postgres: [940, 225, 'PostgreSQL'] };
const size = [170, 60];
// Where each connection starts and ends, and where its numbers stand.
const edges = {
  'players-directory': [[180, 195], [330, 60], [215, 108]], 'players-worker': [[180, 225], [330, 345], [215, 306]], 'players-game': [[180, 210], [650, 245], [560, 226]],
  'social-directory': [[390, 130], [390, 80], [445, 100]], 'worker-game': [[500, 345], [650, 275], [600, 330]], 'directory-game': [[500, 55], [715, 225], [612, 118]], 'game-directory': [[690, 225], [475, 80], [560, 168]],
  'directory-redis': [[500, 40], [940, 40], [720, 34]], 'directory-postgres': [[500, 50], [940, 235], [830, 162]], 'game-postgres': [[820, 255], [940, 255], [880, 275]]
};
const value = (flow, name) => flow.values.find(v => v.name === name)?.value ?? null;
function short(flow) {
  const [first] = flow.values, latency = flow.values.find(v => v.name === 'p95 latency'), players = value(flow, 'Players');
  if (players !== null) return [`${format(players, 'short')} players, ${format(value(flow, 'Bots') ?? 0, 'short')} bots`, `${format(value(flow, 'To the players'), 'Bps')} out, ${format(value(flow, 'From the players'), 'Bps')} in`];
  return [first.value === null ? 'No traffic' : format(first.value, first.unit), latency?.value ? `p95 ${format(latency.value, 's')}` : ''];
}
function drawMap(system) {
  const root = svg('svg', { class: 'map', viewBox: '0 0 1120 400', role: 'img', 'aria-label': 'The parts of the game and their connections. The table below has the same numbers.' });
  root.append(svg('defs', {}, ...['axis', 'series-1', 'critical'].map(c => svg('marker', { id: `arrow-${c}`, viewBox: '0 0 8 8', refX: 7, refY: 4, markerWidth: 8, markerHeight: 8, markerUnits: 'userSpaceOnUse', orient: 'auto' }, svg('path', { d: 'M0 0L8 4L0 8z', fill: `var(--${c})` })))));
  const labels = [];
  for (const flow of system.flows) {
    const [from, to, [x, y]] = edges[`${flow.from}-${flow.to}`];
    const failures = value(flow, 'Failures per minute') ?? 0, active = (flow.values[0].value ?? 0) > 0 || (flow.values[1]?.value ?? 0) > 0;
    const color = failures >= .5 ? 'critical' : active ? 'series-1' : 'axis';
    root.append(svg('line', { x1: from[0], y1: from[1], x2: to[0], y2: to[1], stroke: `var(--${color})`, 'stroke-width': active ? 2 : 1, 'marker-end': `url(#arrow-${color})` }));
    const lines = [...short(flow), failures >= .5 ? `✕ ${format(failures, 'short', 0)} failed/min` : ''].filter(Boolean);
    labels.push(...lines.map((line, i) => svg('text', { x, y: y + i * 15, 'text-anchor': 'middle', class: 'edge' + (i ? ' small' : '') }, line)));
  }
  for (const [id, [x, y, title]] of Object.entries(boxes)) {
    const parts = system.parts.filter(p => p.component === id);
    const worst = id === 'players' ? null : states[parts.length ? Math.max(...parts.map(p => p.state)) : 3];
    const color = worst ? { good: '--good', warning: '--warning', critical: '--critical', none: '--axis' }[worst[0]] : '--axis';
    const ready = parts.filter(p => p.state === 0).length;
    root.append(svg('g', {}, svg('rect', { x, y, width: size[0], height: size[1], rx: 8, fill: 'var(--surface)', stroke: `var(${color})`, 'stroke-width': 2 }),
      svg('text', { x: x + 12, y: y + 25, 'font-weight': 600 }, title),
      svg('text', { x: x + 12, y: y + 45, class: 'small' }, !worst ? 'Game clients' : parts.length > 1 ? `${ready} of ${parts.length} ready` : worst[1])));
  }
  root.append(...labels);
  $('map').replaceChildren(root);
  const names = Object.fromEntries(Object.entries(boxes).map(([id, box]) => [id, box[2]]));
  $('flows').replaceChildren(system.problem ? el('p', { class: 'muted' }, `${system.problem} Start monitoring to see the traffic.`)
    : table(['From', 'To', 'What', 'Measured'], system.flows.map(f => el('tr', {}, el('td', { class: 'nowrap' }, names[f.from]), el('td', { class: 'nowrap' }, names[f.to]), el('td', {}, f.name),
      el('td', {}, f.values.map(v => `${v.name}: ${format(v.value, v.unit)}`).join(' · ')))), 'Connections'));
}
function drawParts(system) {
  const restarts = { DirectoryService: 'restart-directory', GameService: 'restart-game', SocialService: 'restart-social' };
  $('parts').replaceChildren(table(['Part', 'State', 'Detail', ''], system.parts.map(p => el('tr', {}, el('td', { class: 'nowrap' }, ['postgres', 'redis'].includes(p.component) ? boxes[p.component][2] : p.name), el('td', {}, status(...states[p.state])), el('td', {}, p.detail),
    el('td', { class: 'number' }, restarts[p.name] && p.state !== 2 ? el('button', { type: 'button', disabled: busy, onclick: () => act(restarts[p.name]) }, 'Restart') : null))), 'Processes'));
}
function drawWork(stack) {
  const box = $('work'), last = stack.last;
  // A result from before this page was opened says nothing new.
  box.hidden = !stack.running && !(last && asked === last.action);
  if (stack.running) {
    asked = stack.running;
    box.replaceChildren(el('h2', {}, actions[stack.running]), el('p', { role: 'status' }, 'Working. The first start builds the services and can take a few minutes.'), el('pre', {}, stack.output.join('\n')));
  } else if (!box.hidden) {
    box.replaceChildren(el('div', { class: 'bar spread' }, el('h2', {}, status(last.exitCode ? 'critical' : 'good', `${actions[last.action]}: ${last.exitCode ? 'failed' : 'done'}`)),
      el('button', { type: 'button', onclick: () => { asked = ''; box.hidden = true; } }, 'Close')), el('details', { open: last.exitCode !== 0 }, el('summary', { class: 'muted' }, 'Output'), el('pre', {}, last.output.join('\n'))));
  }
}
let shownWork = '', shownSystem = '';
const readSystem = every(5, async () => {
  let answer;
  try { answer = await get('/api/operations/system'); }
  catch (error) { notice(error.message); return; }
  notice(answer.measuring ? 'A benchmark run measures this computer. Operations reads nothing until it ends, so that it does not disturb the result.' : null);
  grafana = answer.grafana;
  busy = answer.measuring || !!answer.stack.running;
  const work = JSON.stringify(answer.stack) + asked;
  if (work !== shownWork) { shownWork = work; drawWork(answer.stack); }
  const system = answer.system;
  const game = system?.parts.filter(p => ['directory', 'game', 'social'].includes(p.component)) ?? [];
  const buttons = [
    game.some(p => p.state !== 2) ? null : 'start-game', game.some(p => p.state !== 2) ? 'stop-game' : null,
    system?.problem ? 'start-monitoring' : 'stop-monitoring'];
  if (game.some(p => p.state === 2) && game.some(p => p.state !== 2)) buttons.unshift('start-game');
  // Draw only what reads differently, so a button keeps its focus.
  const text = JSON.stringify([system, busy]);
  if (text === shownSystem) return;
  shownSystem = text;
  $('actions').replaceChildren(...buttons.filter(Boolean).map(name => el('button', { type: 'button', disabled: busy, class: name.startsWith('start') ? 'primary' : name === 'stop-game' ? 'danger' : null, onclick: () => act(name) }, actions[name])),
    el('a', { class: 'button', href: grafana, target: '_blank', rel: 'noreferrer' }, 'Open Grafana'));
  if (!system) { $('summary').textContent = 'Paused while a benchmark measures.'; return; }
  const down = system.parts.filter(p => p.state !== 0);
  $('summary').replaceChildren(!down.length ? status('good', 'Everything runs.') : down.length === system.parts.length ? status('none', 'The game services are stopped.')
    : status('warning', `${down.length} of ${system.parts.length} parts are not ready.`));
  drawMap(system);
  drawParts(system);
});

const chosen = JSON.parse(sessionStorage.getItem('operations') ?? '{"minutes":30,"variables":{}}');
const keep = () => sessionStorage.setItem('operations', JSON.stringify(chosen));
let closedRows = new Set();
function content(panel, answer) {
  if (panel.problem) return el('p', { class: 'muted' }, panel.problem);
  if (panel.type === 'stat') return stat(panel);
  if (panel.type === 'timeseries') return timeChart(panel, { ...answer, width: Math.max(280, Math.round(($('dashboard').clientWidth || 1200) * (innerWidth <= 700 ? 1 : innerWidth <= 1100 ? Math.max(12, panel.width) / 24 : panel.width / 24)) - 38) });
  if (panel.type === 'table') return panel.table.rows.length ? el('div', { class: 'scroll' }, table(panel.table.columns, panel.table.rows.map(r => el('tr', {}, r.map(c => el('td', {}, c)))), panel.title)) : status('good', 'None');
  return panel.logs.length ? el('div', { class: 'scroll log' }, table(['Time', 'Service', 'Level', 'Message'], panel.logs.map(l => el('tr', {}, el('td', { class: 'nowrap' }, new Date(l.timeUtc).toLocaleTimeString()), el('td', { class: 'nowrap' }, l.service),
    el('td', {}, status(/err|crit|fatal/i.test(l.level) ? 'critical' : 'warning', l.level)), el('td', {}, l.message))), panel.title)) : status('good', 'No warnings or errors in this period');
}
function drawDashboard(answer) {
  const open = new Set([...document.querySelectorAll('#dashboard details[data-key][open]')].map(d => d.dataset.key));
  $('dashboard').replaceChildren(...answer.rows.map(row => {
    const box = el('details', { open: !closedRows.has(row.title) }, el('summary', {}, el('h2', { style: 'display:inline' }, row.title)),
      el('div', { class: 'charts' }, row.panels.map(p => el('section', { class: 'card chart', style: `--span:${p.width}` }, el('header', {}, el('h3', { title: p.description }, p.title)), content(p, answer)))));
    box.addEventListener('toggle', e => { if (e.target === box) box.open ? closedRows.delete(row.title) : closedRows.add(row.title); });
    return box;
  }));
  for (const details of document.querySelectorAll('#dashboard details[data-key]')) details.open = open.has(details.dataset.key);
}
function drawFilters(answer) {
  const text = JSON.stringify([answer.variables, chosen.minutes]);
  if ($('filters').dataset.shown === text) return;
  $('filters').dataset.shown = text;
  const choose = (label, options, now, change) => el('label', {}, label, el('select', { onchange: e => { change(e.target.value); keep(); readDashboard(); } }, options.map(([v, name]) => el('option', { value: v, selected: String(v) === String(now) }, name))));
  $('filters').replaceChildren(...answer.variables.filter(v => v.values.length > 1).map(v => choose(v.name, [['', 'All'], ...v.values.map(x => [x, x])], v.selected, x => { chosen.variables[v.name] = x; })),
    choose('Period', periods, chosen.minutes, x => { chosen.minutes = +x; }));
}
let order = 0;
const dashboards = await get('/api/operations/dashboards');
if (!dashboards.some(d => d.uid === chosen.uid)) chosen.uid = dashboards[0].uid;
function drawTabs() {
  $('tabs').replaceChildren(...dashboards.map(d => el('button', { type: 'button', role: 'tab', 'aria-selected': String(d.uid === chosen.uid), onclick: () => { chosen.uid = d.uid; chosen.variables = {}; keep(); drawTabs(); readDashboard(); } }, d.title.replace('MMORPG ', ''))));
}
drawTabs();
const readDashboard = every(10, async () => {
  const mine = ++order;
  const query = new URLSearchParams({ minutes: chosen.minutes, ...Object.fromEntries(Object.entries(chosen.variables).filter(([, v]) => v).map(([k, v]) => [`var-${k}`, v])) });
  try {
    const answer = await get(`/api/operations/dashboards/${chosen.uid}?${query}`);
    // An older answer never replaces a newer one, and a chart that is being read stays.
    if (mine !== order || !$('tip').hidden) return;
    $('read').textContent = answer.problem ? `${answer.problem} Press Start monitoring to see the charts.` : `Read ${new Date().toLocaleTimeString()}. The same charts as in Grafana.`;
    $('dashboard').hidden = !!answer.problem;
    drawFilters(answer);
    if (!answer.problem) drawDashboard(answer);
  } catch (error) { if (mine === order) $('read').textContent = error.message; }
});
