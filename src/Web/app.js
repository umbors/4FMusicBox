'use strict';

const connection = document.querySelector('#connection');
const pair = document.querySelector('#pair');
const codeField = document.querySelector('#code');
const error = document.querySelector('#error');
const empty = document.querySelector('#empty');
const grid = document.querySelector('#grid');
const controls = document.querySelector('#controls');
const storageKey = 'lol-voice-code';
const fromLink = location.hash.slice(1).trim().toUpperCase();
let code = fromLink;
try { code ||= localStorage.getItem(storageKey) || ''; } catch {}
const validCode = /^[A-Z0-9]{6}$/;
if (!validCode.test(code)) code = '';
if (fromLink) history.replaceState(null, '', location.pathname);

let pendingCommands = 0;
let commandQueue = Promise.resolve();
let refreshing = false;
let connectionVersion = 0;
let renderedCategories = '';
const openStates = new Map();
let commandError = '';

function showError(message) {
  error.textContent = message || '';
  error.hidden = !message;
}

function requestPairing(message) {
  code = '';
  try { localStorage.removeItem(storageKey); } catch {}
  connection.textContent = '等待连接';
  connection.dataset.online = 'false';
  pair.hidden = false;
  grid.hidden = true;
  empty.hidden = true;
  controls.hidden = true;
  showError(message);
}

function render(snapshot) {
  pair.hidden = true;
  grid.hidden = snapshot.categories.length === 0;
  empty.hidden = !grid.hidden;
  controls.hidden = false;
  connection.dataset.online = 'true';
  connection.textContent = snapshot.playingId ? '正在播放' : '电脑已连接';
  showError(snapshot.error || commandError);
  const categories = JSON.stringify(snapshot.categories);
  if (categories !== renderedCategories) {
    for (const section of grid.children) {
      openStates.set(section.dataset.key, section.open);
    }
    const groups = document.createDocumentFragment();
    for (const category of snapshot.categories) {
      groups.append(createCategory(category));
    }
    grid.replaceChildren(groups);
    renderedCategories = categories;
  }
  for (const button of grid.querySelectorAll('.pad')) {
    button.setAttribute('aria-pressed', String(button.dataset.id === snapshot.playingId));
  }
}

function createCategory(category) {
  const section = document.createElement('details');
  section.className = 'category';
  section.dataset.key = category.key;
  section.open = openStates.get(category.key) ?? true;

  const summary = document.createElement('summary');
  summary.append(category.name);
  const count = document.createElement('span');
  count.className = 'category-count';
  count.textContent = category.buttons.length;
  summary.append(count);

  const pads = document.createElement('div');
  pads.className = 'category-pads';
  for (const entry of category.buttons) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'pad';
    button.dataset.id = entry.id;
    button.textContent = entry.name;
    button.addEventListener('click', () => command('/api/play/' + entry.id));
    pads.append(button);
  }
  section.append(summary, pads);
  return section;
}

async function send(path = '/api/board', method = 'GET') {
  const isRefresh = method === 'GET';
  if (!code || (isRefresh && (refreshing || pendingCommands))) return;
  if (isRefresh) refreshing = true;
  const version = ++connectionVersion;
  const abort = new AbortController();
  const timeout = setTimeout(() => abort.abort(), 4500);
  try {
    const response = await fetch(path, {
      method, headers: { 'X-LOL-Voice-Code': code }, signal: abort.signal
    });
    if (version !== connectionVersion) return;
    if (response.status === 401) {
      requestPairing('访问码不正确，请查看电脑端。');
      return;
    }
    if (response.status === 403) {
      connection.textContent = '访问受限';
      connection.dataset.online = 'false';
      grid.hidden = true;
      empty.hidden = true;
      controls.hidden = true;
      showError('电脑端限制了可访问的网段。');
      return;
    }
    const data = await response.json();
    if (version !== connectionVersion) return;
    if (!response.ok) {
      commandError = data.error || '操作失败，请重试。';
      showError(commandError);
      return;
    }
    if (!isRefresh) commandError = '';
    try { localStorage.setItem(storageKey, code); } catch {}
    render(data);
  } catch {
    if (version !== connectionVersion) return;
    connection.textContent = '连接已断开';
    connection.dataset.online = 'false';
    showError('正在重连，请确认电脑端已启动。');
  } finally {
    clearTimeout(timeout);
    if (isRefresh) refreshing = false;
  }
}

function command(path) {
  pendingCommands++;
  commandQueue = commandQueue.then(() => send(path, 'POST')).finally(() => pendingCommands--);
}

document.querySelector('#pair-form').addEventListener('submit', event => {
  event.preventDefault();
  code = codeField.value.trim().toUpperCase();
  if (validCode.test(code)) send();
});
document.querySelector('#stop').addEventListener('click', () => command('/api/stop'));
document.addEventListener('visibilitychange', () => { if (!document.hidden) send(); });
setInterval(() => { if (!document.hidden) send(); }, 1300);

if (code) send();
else requestPairing();
