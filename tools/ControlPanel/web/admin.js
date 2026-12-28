import { $, Refusal, el, every, get, post, status, table } from './panel.js';

const number = value => value === null || value === undefined ? '-' : new Intl.NumberFormat('en').format(value);
const time = value => value ? el('time', { datetime: value, title: new Date(value).toLocaleString() }, ago(value)) : '-';
function ago(value) {
  const seconds = (Date.now() - new Date(value)) / 1000, size = Math.abs(seconds);
  const [amount, unit] = size < 60 ? [size, 's'] : size < 5400 ? [size / 60, 'min'] : size < 129600 ? [size / 3600, 'h'] : [size / 86400, 'days'];
  return seconds < 0 ? `in ${Math.round(amount)} ${unit}` : `${Math.round(amount)} ${unit} ago`;
}
const minutes = [['60', '1 hour'], ['1440', '1 day'], ['10080', '7 days'], ['43200', '30 days'], ['', 'Until it is lifted']];
const accountActions = {
  ban: { name: 'Ban', button: 'danger', times: minutes, now: '10080', ask: (who, until) => `Ban ${who} ${until}? The player is logged out and disconnected at once.` },
  unban: { name: 'Lift the ban' },
  kick: { name: 'Kick', ask: who => `Kick ${who}? The player is logged out, and may log in again.` },
  mute: { name: 'Mute', times: minutes.slice(0, 4), now: '60' },
  unmute: { name: 'Lift the mute' }
};
const orderKinds = {
  grant_gold: { name: 'Give gold', amount: 'Gold', maximum: 'maximumGold', now: '100' },
  take_gold: { name: 'Take gold', amount: 'Gold', maximum: 'maximumGold', now: '100', ask: (who, amount) => `Take ${amount} gold from ${who}?` },
  grant_item: { name: 'Give an item', amount: 'How many', maximum: 'maximumItemQuantity', now: '1' },
  grant_experience: { name: 'Give experience', amount: 'Experience', maximum: 'maximumExperience', now: '100' },
  set_level: { name: 'Set the level', amount: 'Level', maximum: 'maximumLevel', now: '1', ask: (who, amount) => `Set the level of ${who} to ${amount}? Its experience on the way to the next level is lost.` }
};
const orderStates = { open: ['warning', 'Waiting'], done: ['good', 'Done'], failed: ['critical', 'Failed'], cancelled: ['none', 'Cancelled'] };
const places = { equipment: 'Worn', bag_contents: 'Bag', permanent_inventory: 'Inventory', bank: 'Bank', recovery_storage: 'Recovery Storage' };

let catalog = null, names = {}, list = [], next = null, chosen = location.hash.slice(1), view = null, lastList = '';
const nameOf = id => names[id] ?? id;
const catalogOf = group => catalog?.find(c => c.groupId === group);
function notice(text) {
  if ($('notice').textContent === (text ?? '')) return;
  $('notice').hidden = !text;
  $('notice').textContent = text ?? '';
}
const banText = ban => ban.bannedUntil ? `Banned until ${new Date(ban.bannedUntil).toLocaleString()}` : 'Banned';
const playText = play => `${play.characterName} on ${play.shardName ?? play.shardId}${play.leftBehind ? ', leaving' : ''}`;
function state(player) {
  if (player.ban) return status('critical', 'Banned');
  if (player.play) return status(player.play.leftBehind ? 'warning' : 'good', playText(player.play));
  return player.mutedUntil ? status('warning', 'Muted') : status('none', 'Not in the World');
}

// The id of a request that got no answer from the service is kept with the tab, also when the page loads
// again, so sending the same request again counts once.
async function sendOnce(path, body) {
  const key = `unanswered ${path} ${JSON.stringify(body)}`, before = sessionStorage.getItem(key), id = before ?? crypto.randomUUID();
  sessionStorage.setItem(key, id);
  try {
    const answer = await post(path, { operationId: id, ...body });
    sessionStorage.removeItem(key);
    return { answer, note: before ? 'done, as the request that got no answer before' : 'done' };
  } catch (error) {
    // Only these say that the service took nothing.
    if (error instanceof Refusal && [400, 404, 409].includes(error.code)) sessionStorage.removeItem(key);
    throw error;
  }
}
// One form at a time sends, and says beside its button what came of it.
function form(fields, button, submit) {
  const result = el('p', { class: 'result', role: 'status' });
  const node = el('form', {}, el('div', { class: 'bar' }, fields, button), result);
  node.addEventListener('submit', async event => {
    event.preventDefault();
    button.disabled = true;
    result.replaceChildren();
    try {
      const said = await submit();
      if (said) result.replaceChildren(status(...said));
    } catch (error) { result.replaceChildren(status('critical', error.message)); }
    button.disabled = false;
  });
  return node;
}
const reasonField = () => el('input', { required: true, maxlength: 200, placeholder: 'Kept in the history', autocomplete: 'off' });

function accountForm(player) {
  const offered = [player.ban ? 'unban' : 'ban', 'kick', player.mutedUntil ? 'unmute' : 'mute'];
  const kind = el('select', {}, offered.map(name => el('option', { value: name }, accountActions[name].name)));
  const length = el('select'), lengthLabel = el('label', {}, 'For how long', length), reason = reasonField(), button = el('button', { type: 'submit' });
  const change = () => {
    const action = accountActions[kind.value];
    lengthLabel.hidden = !action.times;
    length.replaceChildren(...(action.times ?? []).map(([value, text]) => el('option', { value, selected: value === action.now }, text)));
    button.textContent = action.name;
    button.className = action.button ?? 'primary';
  };
  kind.addEventListener('change', change);
  change();
  return form([el('label', {}, 'Action', kind), lengthLabel, el('label', { class: 'wide' }, 'Reason', reason)], button, async () => {
    const name = kind.value, action = accountActions[name], until = length.value ? `for ${length.selectedOptions[0].text}` : 'until the ban is lifted';
    if (action.ask && !confirm(action.ask(player.username, until))) return null;
    const { note } = await sendOnce(`/api/admin/players/${player.accountId}/${name}`, { reason: reason.value, minutes: action.times && length.value ? Number(length.value) : null });
    reason.value = '';
    readPlayer();
    readPlayers();
    return ['good', `${action.name}: ${note}`];
  });
}
function orderForm(character) {
  const group = character.homeGroup;
  const kind = el('select', {}, Object.entries(orderKinds).map(([value, k]) => el('option', { value }, k.name)));
  const amount = el('input', { type: 'number', min: 1, step: 1, required: true }), amountName = el('span'), reason = reasonField(), button = el('button', { type: 'submit', class: 'primary' });
  const item = el('input', { list: 'items', placeholder: 'Name or id', autocomplete: 'off' }), itemLabel = el('label', {}, 'Item', item);
  const change = () => {
    const chosenKind = orderKinds[kind.value], maximum = catalogOf(group)?.[chosenKind.maximum];
    amountName.textContent = chosenKind.amount;
    amount.value = chosenKind.now;
    if (maximum) amount.max = maximum;
    itemLabel.hidden = kind.value !== 'grant_item';
    item.required = !itemLabel.hidden;
    button.textContent = chosenKind.name;
  };
  kind.addEventListener('change', change);
  change();
  return form([el('label', {}, 'Action', kind), itemLabel, el('label', {}, amountName, amount), el('label', { class: 'wide' }, 'Reason', reason)], button, async () => {
    const chosenKind = orderKinds[kind.value];
    let itemDefinitionId = null;
    if (kind.value === 'grant_item') {
      const typed = item.value.trim().toLowerCase();
      itemDefinitionId = catalogOf(group)?.items.find(i => i.definitionId === typed || nameOf(i.definitionId).toLowerCase() === typed)?.definitionId;
      if (!itemDefinitionId) return ['critical', `There is no item called ${item.value.trim()}.`];
    }
    if (chosenKind.ask && !confirm(chosenKind.ask(character.name, number(Number(amount.value))))) return null;
    const { answer: order, note } = await sendOnce(`/api/admin/groups/${encodeURIComponent(group)}/characters/${character.characterId}/orders`, { kind: kind.value, amount: Number(amount.value), itemDefinitionId, reason: reason.value });
    readPlayer();
    if (order.status === 'failed') return ['critical', order.failure];
    reason.value = '';
    return order.status === 'open' ? ['none', 'The order is on its way. The orders below show when it is done.'] : ['good', `${chosenKind.name}: ${note}`];
  });
}

const orderText = order => order.kind === 'grant_item' ? `Give ${number(order.amount)} ${nameOf(order.itemDefinitionId)}` : `${orderKinds[order.kind]?.name ?? order.kind}: ${number(order.amount)}`;
async function cancel(group, order) {
  try { await post(`/api/admin/groups/${encodeURIComponent(group)}/orders/${order.id}/cancel`); notice(null); }
  catch (error) { notice(error.message); }
  readPlayer();
}
const fold = (title, count, content, open) => el('details', { open }, el('summary', {}, el('h3', { style: 'display:inline' }, title), ` ${count}`), content);
const orNone = (rows, make) => rows.length ? el('div', { class: 'scroll' }, make()) : el('p', { class: 'muted' }, 'None');
function characterData(character, live, problem, opened) {
  if (!character.homeGroup) return el('p', { class: 'muted' }, 'This character has never been in the World, so there is nothing to change yet.');
  if (!live) return el('p', { class: 'muted' }, problem ?? 'Reading the character.');
  const facts = [['Level', number(live.level)], ['Experience', live.experienceToNextLevel ? `${number(live.experience)} of ${number(live.experienceToNextLevel)}` : 'Highest level'], ['Gold', number(live.gold)],
    ['State', live.inWorld ? status('good', 'In the World') : status('none', 'Not in the World')]];
  const isOpen = (name, standard) => opened.has(name) ? opened.get(name) : standard;
  const section = (name, count, content, standard) => {
    const box = fold(name, count, content, isOpen(name, standard));
    box.addEventListener('toggle', () => opened.set(name, box.open));
    return box;
  };
  return el('div', {}, el('dl', { class: 'facts' }, facts.map(([name, value]) => el('div', {}, el('dt', {}, name), el('dd', {}, value)))),
    section('Orders', live.orders.length, orNone(live.orders, () => table(['When', 'Order', 'State', 'Reason', ''], live.orders.map(o => el('tr', {}, el('td', { class: 'nowrap' }, time(o.createdAt)), el('td', {}, orderText(o)),
      el('td', {}, status(...orderStates[o.status]), o.failure ? el('div', { class: 'muted' }, o.failure) : null), el('td', {}, o.reason),
      el('td', { class: 'number' }, o.status === 'open' ? el('button', { type: 'button', onclick: () => cancel(character.homeGroup, o) }, 'Cancel') : null))), 'Orders')), true),
    section('Items', live.items.length, orNone(live.items, () => table(['Item', 'Where', { name: 'Quantity', number: true }], live.items.map(i => el('tr', {}, el('td', { title: i.definitionId }, nameOf(i.definitionId)), el('td', {}, places[i.place] ?? i.place),
      el('td', { class: 'number' }, number(i.quantity)))), 'Items')), true),
    section('Gold history', live.goldChanges.length, orNone(live.goldChanges, () => table(['When', 'Source', { name: 'Change', number: true }, { name: 'Balance', number: true }], live.goldChanges.map(g => el('tr', {}, el('td', { class: 'nowrap' }, time(g.createdAt)),
      el('td', {}, `${g.sourceKind.replaceAll('_', ' ')}: ${nameOf(g.sourceId)}`), el('td', { class: 'number' }, `${g.delta > 0 ? '+' : ''}${number(g.delta)}`), el('td', { class: 'number' }, number(g.balanceAfter)))), 'Gold history')), false),
    section('Quests', `${live.activeQuests.length} active, ${live.completedQuests} completed`, orNone(live.activeQuests, () => table(['Quest', 'Step', 'Accepted'], live.activeQuests.map(q => el('tr', {}, el('td', { title: q.questId }, nameOf(q.questId)), el('td', {}, q.stepId),
      el('td', {}, time(q.acceptedAt)))), 'Active quests')), false));
}

// Unlike replaceChildren, it leaves out what is null.
const fill = (node, ...children) => node.replaceChildren(...children.filter(child => child));
// The forms stay while the numbers around them change, so nothing that somebody types is lost.
function openPlayer(answer) {
  const head = el('div'), actions = el('div'), past = el('div');
  const characters = answer.characters.map(character => {
    const data = el('div');
    return { character, data, opened: new Map(), shown: '', node: el('section', { class: 'card' }, el('h2', {}, character.name), character.homeGroup ? orderForm(character) : null, data) };
  });
  view = { account: answer.player.accountId, key: '', head, actions, past, characters, shape: shapeOf(answer) };
  $('player').replaceChildren(el('section', { class: 'card' }, head, actions, past), ...(characters.length ? characters.map(c => c.node) : [el('section', { class: 'card muted' }, 'This account has no characters.')]));
}
const shapeOf = answer => JSON.stringify(answer.characters.map(c => [c.characterId, c.homeGroup]));
function drawPlayer(answer, lives) {
  if (view?.account !== answer.player.accountId || view.shape !== shapeOf(answer)) openPlayer(answer);
  const player = answer.player;
  const key = JSON.stringify([player.accountId, !!player.ban, !!player.mutedUntil]);
  if (view.key !== key) {
    // The result of the action that changed this stays readable.
    const said = [...view.actions.querySelectorAll('.result > *')];
    view.key = key;
    view.actions.replaceChildren(accountForm(player));
    view.actions.querySelector('.result').append(...said);
  }
  fill(view.head, el('div', { class: 'bar spread' }, el('h2', {}, player.username), state(player)),
    el('p', { class: 'muted' }, 'Registered ', time(player.createdAt), ', last login ', time(player.lastLoginAt), answer.isLoggedIn ? ', logged in' : '', '.'),
    player.ban ? el('p', {}, status('critical', banText(player.ban)), ` Reason: ${player.ban.reason}`) : null,
    player.mutedUntil ? el('p', {}, status('warning', `Muted until ${new Date(player.mutedUntil).toLocaleString()}`)) : null);
  fill(view.past, answer.actions.length ? el('div', { class: 'scroll' }, table(['When', 'Action', 'Until', 'Reason'], answer.actions.map(a => el('tr', {}, el('td', { class: 'nowrap' }, time(a.createdAt)), el('td', {}, accountActions[a.action]?.name ?? a.action),
    el('td', { class: 'nowrap' }, a.until ? new Date(a.until).toLocaleString() : ''), el('td', {}, a.reason))), 'Actions on this account')) : null);
  view.characters.forEach((shown, i) => {
    const text = JSON.stringify([lives[i], Math.floor(Date.now() / 60000)]);
    if (text === shown.shown) return;
    shown.shown = text;
    shown.data.replaceChildren(characterData(answer.characters[i], lives[i].live, lives[i].problem, shown.opened));
  });
}
let reading = 0;
async function readPlayer() {
  if (!chosen) return;
  const mine = ++reading;
  try {
    const answer = await get(`/api/admin/players/${chosen}`);
    const lives = await Promise.all(answer.characters.map(async c => {
      if (!c.homeGroup) return {};
      // A Shard Group that started later has its own limits and items.
      if (catalog && !catalogOf(c.homeGroup)) catalog = null;
      try { return { live: await get(`/api/admin/groups/${encodeURIComponent(c.homeGroup)}/characters/${c.characterId}`) }; }
      catch (error) { return { problem: error.message }; }
    }));
    if (mine === reading) drawPlayer(answer, lives);
  } catch (error) {
    if (mine === reading && error.code === 404) { choose(''); notice(error.message); }
  }
}
function choose(account) {
  chosen = account;
  history.replaceState(null, '', account ? `#${account}` : location.pathname);
  view = null;
  $('player').replaceChildren(el('section', { class: 'card muted' }, account ? 'Reading the player.' : 'Choose a player to see the account and its characters.'));
  drawPlayers();
  readPlayer();
}

function drawPlayers() {
  const text = JSON.stringify([list, chosen, Math.floor(Date.now() / 60000)]);
  if (text === lastList) return;
  lastList = text;
  const focused = document.activeElement?.dataset?.account;
  $('players').replaceChildren(list.length ? table(['Player', 'Characters', 'State', 'Last login'], list.map(p => el('tr', { class: p.accountId === chosen ? 'chosen' : null },
    el('td', {}, el('button', { type: 'button', class: 'link', 'data-account': p.accountId, 'aria-current': p.accountId === chosen ? 'true' : null, onclick: () => choose(p.accountId) }, p.username)),
    el('td', {}, p.characters.join(', ') || '-'), el('td', {}, state(p)), el('td', { class: 'nowrap' }, time(p.lastLoginAt)))), 'Players') : el('p', { class: 'muted' }, 'No player matches.'));
  if (focused) document.querySelector(`[data-account="${focused}"]`)?.focus();
  $('more').hidden = !next;
}
const pageOf = after => {
  const query = new URLSearchParams({ text: $('text').value.trim(), online: $('filter').value === 'online', banned: $('filter').value === 'banned' });
  if (after) query.set('after', after);
  return get(`/api/admin/players?${query}`);
};
let search = 0, pages = 1;
async function readPlayers() {
  const mine = ++search;
  try {
    const found = [];
    let after = null;
    // Every page that is open, so the list does not shrink when it is read again.
    for (let i = 0; i < pages; i++) {
      const page = await pageOf(after);
      found.push(...page.players);
      after = page.next;
      if (!after) break;
    }
    const totals = await get('/api/admin/totals');
    if (mine !== search) return;
    list = found;
    next = after;
    $('summary').textContent = `${number(totals.online)} in the World · ${number(totals.accounts)} accounts, ${number(totals.newAccounts)} new in 24 hours · ${number(totals.characters)} characters · ${number(totals.banned)} banned`;
    drawPlayers();
    if (!catalog) await readCatalog();
    notice(null);
  } catch (error) { if (mine === search) { notice(error.message); if (!list.length) $('summary').textContent = 'The players cannot be read now.'; } }
}
async function readCatalog() {
  const answer = await get('/api/admin/catalog');
  catalog = answer.groups;
  names = answer.names;
  const items = new Set(catalog.flatMap(c => c.items.filter(i => i.isGrantable).map(i => i.definitionId)));
  $('items').replaceChildren(...[...items].map(id => el('option', { value: nameOf(id) }, id)));
}
let typing;
const searchAgain = () => { pages = 1; readPlayers(); };
$('search').addEventListener('submit', event => { event.preventDefault(); searchAgain(); });
$('text').addEventListener('input', () => { clearTimeout(typing); typing = setTimeout(searchAgain, 300); });
$('filter').addEventListener('change', searchAgain);
$('more').addEventListener('click', () => { pages++; readPlayers(); });
// The list and its counts read every account, so they follow more slowly than the chosen player.
let turn = 0;
every(5, async () => { if (turn++ % 6 === 0 || !catalog) await readPlayers(); await readPlayer(); });
