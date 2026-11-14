'use strict';

/* ============================================================
   DeskBox · 交互原型
   纯前端演示：不读写真实文件、不修改系统设置
   ============================================================ */

/* ---------------- 小工具 ---------------- */

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
}[c]));

let uidSeq = 0;
const uid = () => `i_${Date.now().toString(36)}_${(++uidSeq).toString(36)}`;

const extOf = (name) => (String(name).split('.').pop() || '').toLowerCase();
const baseName = (name) => String(name).replace(/\.(lnk|url|exe)$/i, '');
const hasFiles = (e) => !!e.dataTransfer && Array.from(e.dataTransfer.types || []).includes('Files');

/* ---------------- 图标 ---------------- */

const ICONS = {
  search: '<circle cx="11" cy="11" r="7"/><path d="m20 20-3.6-3.6"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  close: '<path d="M6 6l12 12M18 6 6 18"/>',
  check: '<path d="m5 12 4.5 4.5L19 7"/>',
  chevron: '<path d="m9 6 6 6-6 6"/>',
  chevronLeft: '<path d="m15 18-6-6 6-6"/>',
  gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.7 1.7 0 0 0 .34 1.87l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.7 1.7 0 0 0-1.87-.34 1.7 1.7 0 0 0-1.03 1.56V21a2 2 0 1 1-4 0v-.09A1.7 1.7 0 0 0 8.9 19.3a1.7 1.7 0 0 0-1.87.34l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.7 1.7 0 0 0 .34-1.87 1.7 1.7 0 0 0-1.56-1.03H3a2 2 0 1 1 0-4h.09A1.7 1.7 0 0 0 4.7 8.9a1.7 1.7 0 0 0-.34-1.87l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.7 1.7 0 0 0 1.87.34H9.1a1.7 1.7 0 0 0 1.03-1.56V3a2 2 0 1 1 4 0v.09a1.7 1.7 0 0 0 1.03 1.56 1.7 1.7 0 0 0 1.87-.34l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.7 1.7 0 0 0-.34 1.87v.04A1.7 1.7 0 0 0 20.91 10H21a2 2 0 1 1 0 4h-.09a1.7 1.7 0 0 0-1.51 1z"/>',
  grid: '<rect x="3.5" y="3.5" width="7" height="7" rx="2"/><rect x="13.5" y="3.5" width="7" height="7" rx="2"/><rect x="3.5" y="13.5" width="7" height="7" rx="2"/><rect x="13.5" y="13.5" width="7" height="7" rx="2"/>',
  app: '<rect x="3.5" y="3.5" width="17" height="17" rx="4"/><circle cx="9" cy="9" r="1"/><circle cx="15" cy="9" r="1"/><circle cx="9" cy="15" r="1"/><circle cx="15" cy="15" r="1"/>',
  chat: '<path d="M21 14.5a2.5 2.5 0 0 1-2.5 2.5H8l-4 4V5.5A2.5 2.5 0 0 1 6.5 3h12A2.5 2.5 0 0 1 21 5.5z"/>',
  globe: '<circle cx="12" cy="12" r="8.5"/><path d="M3.5 12h17M12 3.5c2.4 2.3 3.7 5.3 3.7 8.5s-1.3 6.2-3.7 8.5c-2.4-2.3-3.7-5.3-3.7-8.5S9.6 5.8 12 3.5z"/>',
  code: '<path d="m8.5 8-4.5 4 4.5 4M15.5 8l4.5 4-4.5 4M13.5 6l-3 12"/>',
  folder: '<path d="M3.5 7.5a2 2 0 0 1 2-2h4l2 2h7a2 2 0 0 1 2 2v7.5a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z"/>',
  terminal: '<rect x="3" y="4" width="18" height="16" rx="2.5"/><path d="m7 9 3 3-3 3M13 15h4"/>',
  music: '<path d="M9 18V6l10-2v11"/><circle cx="6.5" cy="18" r="2.5"/><circle cx="16.5" cy="15" r="2.5"/>',
  mail: '<rect x="3" y="5" width="18" height="14" rx="2.5"/><path d="m3.5 7 8.5 6 8.5-6"/>',
  calendar: '<rect x="3.5" y="5" width="17" height="16" rx="2.5"/><path d="M8 3v4M16 3v4M3.5 10h17"/>',
  camera: '<path d="M4 8h3l1.5-2h7L17 8h3a1.5 1.5 0 0 1 1.5 1.5v8A1.5 1.5 0 0 1 20 19H4a1.5 1.5 0 0 1-1.5-1.5v-8A1.5 1.5 0 0 1 4 8z"/><circle cx="12" cy="13.5" r="3.2"/>',
  calc: '<rect x="5" y="3" width="14" height="18" rx="2.5"/><path d="M8 7h8M8 11h2M12 11h2M16 11h.01M8 15h2M12 15h2M16 15h.01M8 19h5"/>',
  archive: '<path d="M4 7h16v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2z"/><path d="M3 3.5h18V7H3zM10 11h4"/>',
  activity: '<path d="M3 12h4l2.5-7 4 14 2.5-7h5"/>',
  note: '<rect x="4" y="3" width="16" height="18" rx="2.5"/><path d="M8 8h8M8 12h8M8 16h5"/>',
  palette: '<path d="M12 3a9 9 0 0 0 0 18h1.5a2 2 0 0 0 1.2-3.6c-.7-.5-.3-1.4.5-1.4H17a4 4 0 0 0 4-4c0-5-4-9-9-9z"/><circle cx="7.5" cy="11" r=".8"/><circle cx="10" cy="7.5" r=".8"/><circle cx="14.5" cy="7.5" r=".8"/>',
  clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
  gamepad: '<path d="M7 8h10a5 5 0 0 1 4.7 6.7l-.8 2.2a2.2 2.2 0 0 1-3.8.7L15 15H9l-2.1 2.6a2.2 2.2 0 0 1-3.8-.7l-.8-2.2A5 5 0 0 1 7 8z"/><path d="M8 11v3M6.5 12.5h3M15.5 12h.01M18 13.5h.01"/>',
  trash: '<path d="M4 7h16M9 7V4.5h6V7M6 7l1 13h10l1-13M10 11v5M14 11v5"/>',
  shield: '<path d="M12 3 5 6v5.5c0 4.2 2.8 7.7 7 9.5 4.2-1.8 7-5.3 7-9.5V6z"/><path d="m9 12 2 2 4-4"/>',
  external: '<path d="M14 4h6v6M20 4l-9 9"/><path d="M19 14v4a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2h4"/>',
  rename: '<path d="M4 20h4l10-10-4-4L4 16z"/><path d="m13.5 5.5 4 4"/>',
  crop: '<rect x="3" y="3" width="18" height="18" rx="3"/><circle cx="9" cy="9" r="1.6"/><path d="m4 17 5-5 4 4 3-3 4 4"/>',
  move: '<path d="M12 3v18M3 12h18M12 3l-3 3M12 3l3 3M12 21l-3-3M12 21l3-3M3 12l3-3M3 12l3 3M21 12l-3-3M21 12l-3 3"/>',
  monitor: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>',
  image: '<rect x="3" y="4" width="18" height="16" rx="2.5"/><circle cx="8.5" cy="9" r="1.5"/><path d="m4 17 5-5 4 4 3-3 4 4"/>',
  power: '<path d="M12 3v9"/><path d="M6.5 6.5a8 8 0 1 0 11 0"/>',
  bolt: '<path d="M13 2 4.5 13.5H11l-1 8.5L19.5 10H13z"/>',
  sparkle: '<path d="M12 3v5M12 16v5M4.5 12h5M14.5 12h5M6.7 6.7l3.1 3.1M14.2 14.2l3.1 3.1M17.3 6.7l-3.1 3.1M9.8 14.2l-3.1 3.1"/>',
  theme: '<path d="M12 3a9 9 0 1 0 9 9c0-.5-.04-1-.12-1.48A5.5 5.5 0 0 1 12 3z"/>',
  play: '<path d="M8 5.5v13l10.5-6.5z"/>',
  film: '<rect x="3" y="4" width="18" height="16" rx="2.5"/><path d="M7 4v16M17 4v16M3 9h4M3 15h4M17 9h4M17 15h4"/>',
  book: '<path d="M4 4.5A2.5 2.5 0 0 1 6.5 2H20v18H6.5A2.5 2.5 0 0 1 4 17.5z"/><path d="M4 17.5A2.5 2.5 0 0 1 6.5 15H20M8 6h8M8 10h6"/>',
};

function icon(name, cls = '') {
  const body = ICONS[name] || ICONS.app;
  return `<svg class="ico ${cls}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${body}</svg>`;
}

/* ---------------- 配色 ---------------- */

const PALETTES = {
  green: ['#3ddc97', '#0f9d63'],
  blue: ['#5aa9ff', '#1f6feb'],
  indigo: ['#8b9dff', '#4f5bd5'],
  amber: ['#ffca5f', '#ef9012'],
  slate: ['#697586', '#2d3748'],
  rose: ['#ff7d9c', '#d62b5b'],
  cyan: ['#4fdcf0', '#0891b2'],
  red: ['#ff8476', '#d93a2b'],
  purple: ['#b18cff', '#7c3aed'],
  teal: ['#4fd1c5', '#0d9488'],
  brown: ['#d2a679', '#9a6b2f'],
  steel: ['#94a3b8', '#475569'],
  pink: ['#ff9ecb', '#db2777'],
  lime: ['#b7e26b', '#65a30d'],
  navy: ['#5b7cfa', '#233876'],
};

const PAL_KEYS = Object.keys(PALETTES);
const pal = (name) => PALETTES[name] || PALETTES.blue;
const palStyle = (name) => {
  const [a, b] = pal(name);
  return `--a:${a};--b:${b}`;
};

function pickPal(seed) {
  let h = 0;
  for (let i = 0; i < seed.length; i++) h = (h * 31 + seed.charCodeAt(i)) >>> 0;
  return PAL_KEYS[h % PAL_KEYS.length];
}

/* ---------------- 默认数据 ---------------- */

const DEFAULT_CATEGORIES = [
  { id: 'c_common', name: '常用' },
  { id: 'c_tools', name: '工具' },
  { id: 'c_games', name: '游戏' },
];

const DEFAULT_ITEMS = [
  { id: 'i_wechat', cat: 'c_common', name: '微信', icon: 'chat', pal: 'green' },
  { id: 'i_browser', cat: 'c_common', name: '浏览器', icon: 'globe', pal: 'blue' },
  { id: 'i_vscode', cat: 'c_common', name: 'VS Code', icon: 'code', pal: 'indigo' },
  { id: 'i_files', cat: 'c_common', name: '文件管理器', icon: 'folder', pal: 'amber' },
  { id: 'i_terminal', cat: 'c_common', name: '终端', icon: 'terminal', pal: 'slate' },
  { id: 'i_music', cat: 'c_common', name: '音乐', icon: 'music', pal: 'rose' },
  { id: 'i_mail', cat: 'c_common', name: '邮件', icon: 'mail', pal: 'cyan' },
  { id: 'i_calendar', cat: 'c_common', name: '日历', icon: 'calendar', pal: 'red' },
  { id: 'i_bilibili', cat: 'c_common', name: '哔哩哔哩', icon: 'play', pal: 'pink' },
  { id: 'i_jianying', cat: 'c_common', name: '剪映', icon: 'film', pal: 'slate' },
  { id: 'i_quark', cat: 'c_common', name: '夸克', icon: 'globe', pal: 'blue' },
  { id: 'i_photos', cat: 'c_common', name: '照片', icon: 'image', pal: 'teal' },
  { id: 'i_excel', cat: 'c_common', name: 'Excel', icon: 'calc', pal: 'green' },
  { id: 'i_word', cat: 'c_common', name: 'Word', icon: 'note', pal: 'blue' },
  { id: 'i_meeting', cat: 'c_common', name: '腾讯会议', icon: 'film', pal: 'blue' },
  { id: 'i_reading', cat: 'c_common', name: '微信读书', icon: 'book', pal: 'amber' },
  { id: 'i_shot', cat: 'c_tools', name: '截图', icon: 'camera', pal: 'purple' },
  { id: 'i_calc', cat: 'c_tools', name: '计算器', icon: 'calc', pal: 'teal' },
  { id: 'i_zip', cat: 'c_tools', name: '压缩包', icon: 'archive', pal: 'brown' },
  { id: 'i_settings', cat: 'c_tools', name: '系统设置', icon: 'gear', pal: 'steel' },
  { id: 'i_task', cat: 'c_tools', name: '任务管理器', icon: 'activity', pal: 'lime' },
  { id: 'i_notepad', cat: 'c_tools', name: '记事本', icon: 'note', pal: 'blue' },
  { id: 'i_paint', cat: 'c_tools', name: '画图', icon: 'palette', pal: 'pink' },
  { id: 'i_steam', cat: 'c_games', name: 'Steam', icon: 'gamepad', pal: 'navy' },
  { id: 'i_play', cat: 'c_games', name: '游戏中心', icon: 'gamepad', pal: 'purple' },
  { id: 'i_cloud', cat: 'c_games', name: '云游戏', icon: 'globe', pal: 'cyan' },
];

const DESK_ICONS = [
  { name: '此电脑', icon: 'monitor' },
  { name: '回收站', icon: 'trash' },
  { name: '项目', icon: 'folder' },
  { name: '截图.png', icon: 'image' },
  { name: '文档', icon: 'note' },
];

const SCAN_ITEMS = [
  { id: 's_qq', name: 'QQ', icon: 'chat', pal: 'teal', loc: '桌面' },
  { id: 's_chrome', name: 'Chrome', icon: 'globe', pal: 'blue', loc: '桌面' },
  { id: 's_netease', name: '网易云音乐', icon: 'music', pal: 'rose', loc: '桌面' },
  { id: 's_dingtalk', name: '钉钉', icon: 'chat', pal: 'blue', loc: '桌面' },
  { id: 's_feishu', name: '飞书', icon: 'sparkle', pal: 'cyan', loc: '桌面' },
  { id: 's_obsidian', name: 'Obsidian', icon: 'note', pal: 'purple', loc: '公共桌面' },
  { id: 's_notion', name: 'Notion', icon: 'note', pal: 'slate', loc: '公共桌面' },
  { id: 's_steam', name: 'Steam', icon: 'gamepad', pal: 'navy', loc: '桌面' },
];

/* ---------------- 状态 ---------------- */

const LS_KEY = 'deskbox-preview-v1';

function defaultState() {
  return {
    v: 1,
    theme: 'system',
    ballTop: 0.46,
    hideDesktopIcons: false,
    autoStart: true,
    hotkeyEnabled: true,
    collapseOnLaunch: true,
    wizardDone: false,
    activeCat: 'c_common',
    categories: DEFAULT_CATEGORIES.map((c) => ({ ...c })),
    items: DEFAULT_ITEMS.map((i) => ({ ...i })),
  };
}

function loadState() {
  try {
    const raw = localStorage.getItem(LS_KEY);
    if (raw) {
      const s = JSON.parse(raw);
      if (s && s.v === 1 && Array.isArray(s.categories) && s.categories.length) {
        const merged = { ...defaultState(), ...s };
        merged.items = Array.isArray(s.items) ? s.items : [];
        if (!merged.categories.some((c) => c.id === merged.activeCat)) {
          merged.activeCat = merged.categories[0].id;
        }
        return merged;
      }
    }
  } catch (_) { /* 忽略损坏的本地数据 */ }
  return defaultState();
}

let state = loadState();
const ui = {
  query: '',
  selected: null,
  view: 'library',
  dragItemId: null,
  dragEndedAt: 0,
};

const mql = window.matchMedia('(prefers-color-scheme: dark)');
let saveTimer = null;
let toastTimer = null;
let openMenuEl = null;
let wizard = null;

/* ---------------- DOM ---------------- */

const el = {
  wallpaper: $('.wallpaper'),
  desktopIcons: $('#desktopIcons'),
  ball: $('#ball'),
  panel: $('#panel'),
  libraryView: $('#libraryView'),
  settingsView: $('#settingsView'),
  tabs: $('#tabs'),
  addBtn: $('#addBtn'),
  settingsBtn: $('#settingsBtn'),
  backBtn: $('#backBtn'),
  search: $('#search'),
  searchWrap: $('.search-wrap'),
  clearSearch: $('#clearSearch'),
  grid: $('#grid'),
  empty: $('#empty'),
  emptyTitle: $('#emptyTitle'),
  footInfo: $('#footInfo'),
  panelBody: $('#panelBody'),
  settingsBody: $('#settingsBody'),
  previewBar: $('#previewBar'),
  themeBtn: $('#themeBtn'),
  wizardBtn: $('#wizardBtn'),
  resetBtn: $('#resetBtn'),
  desktopToggle: $('#desktopToggle'),
  toast: $('#toast'),
  menuLayer: $('#menuLayer'),
  modalLayer: $('#modalLayer'),
  filePicker: $('#filePicker'),
};

/* ---------------- 主题 ---------------- */

function resolvedTheme() {
  if (state.theme === 'system') return mql.matches ? 'dark' : 'light';
  return state.theme;
}

const THEME_LABEL = { system: '跟随系统', light: '浅色', dark: '深色' };

function applyTheme() {
  document.documentElement.dataset.theme = resolvedTheme();
  el.themeBtn.title = `主题：${THEME_LABEL[state.theme]}（点击切换）`;
}

mql.addEventListener('change', () => {
  if (state.theme === 'system') {
    applyTheme();
    if (ui.view === 'settings') renderSettings();
  }
});

/* ---------------- 持久化 ---------------- */

function save() {
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => {
    try { localStorage.setItem(LS_KEY, JSON.stringify(state)); } catch (_) { /* 忽略 */ }
  }, 150);
}

/* ---------------- 数据辅助 ---------------- */

const getItem = (id) => state.items.find((i) => i.id === id);
const catName = (id) => (state.categories.find((c) => c.id === id) || {}).name || '未分类';

function visibleItems() {
  const q = ui.query.trim().toLowerCase();
  if (q) {
    return state.items.filter((it) =>
      it.name.toLowerCase().includes(q) || catName(it.cat).toLowerCase().includes(q));
  }
  return state.items.filter((it) => it.cat === state.activeCat);
}

/* ---------------- 渲染 ---------------- */

function renderTabs() {
  el.tabs.innerHTML = state.categories.map((c) => {
    const active = !ui.query && c.id === state.activeCat;
    return `<button class="tab${active ? ' active' : ''}" data-cat="${c.id}" type="button" role="tab" aria-selected="${active}">${esc(c.name)}</button>`;
  }).join('');
}

function tileHTML(item) {
  const selected = ui.selected === item.id;
  return `<button class="tile${selected ? ' selected' : ''}" type="button" draggable="true" data-id="${item.id}" title="${esc(item.name)}" aria-label="${esc(item.name)}">
    <span class="tile-icon" style="${palStyle(item.pal)}">${icon(item.icon)}</span>
    <span class="tile-name">${esc(item.name)}</span>
    ${ui.query ? `<span class="tile-cat" title="${esc(catName(item.cat))}"></span>` : ''}
  </button>`;
}

function renderGrid() {
  const list = visibleItems();
  if (ui.selected && !list.some((i) => i.id === ui.selected)) ui.selected = null;

  el.grid.innerHTML = list.map(tileHTML).join('');
  el.empty.hidden = list.length > 0;

  if (!list.length) {
    if (ui.query) {
      el.emptyTitle.textContent = '没有找到结果';
      el.empty.querySelector('.empty-desc').textContent = '换个关键词，或清空搜索试试';
    } else {
      el.emptyTitle.textContent = '这个分类还是空的';
      el.empty.querySelector('.empty-desc').textContent = '把程序拖进来，或点击右上角 ＋ 添加';
    }
  }
  renderFoot();
}

function renderFoot() {
  const n = visibleItems().length;
  el.footInfo.textContent = ui.query
    ? `全部分类 · ${n} 个结果`
    : `${n} 个项目 · 右键管理`;
}

function updateSearchUI() {
  el.searchWrap.classList.toggle('has-value', !!ui.query);
}

function renderAll() {
  renderTabs();
  renderGrid();
  updateSearchUI();
  applyTheme();
  updateDesktopIcons();
  updateDesktopToggle();
}

/* ---------------- 桌面图标（模拟） ---------------- */

function renderDesktopIcons() {
  el.desktopIcons.innerHTML = DESK_ICONS.map((d) => `
    <div class="desk-icon">
      <div class="desk-icon-art">${icon(d.icon)}</div>
      <span>${esc(d.name)}</span>
    </div>`).join('');
}

function updateDesktopIcons() {
  el.desktopIcons.classList.toggle('hidden', !!state.hideDesktopIcons);
}

function updateDesktopToggle() {
  el.desktopToggle.checked = !!state.hideDesktopIcons;
}

function setDesktopIcons(v, silent = false) {
  state.hideDesktopIcons = !!v;
  save();
  updateDesktopIcons();
  updateDesktopToggle();
  if (ui.view === 'settings') renderSettings();
  if (!silent) {
    toast(state.hideDesktopIcons
      ? '桌面图标已隐藏 · 右键桌面可恢复'
      : '桌面图标已恢复');
  }
}

/* ---------------- 面板定位与开合 ---------------- */

function positionBall() {
  const ratio = typeof state.ballTop === 'number' ? state.ballTop : 0.46;
  const maxTop = Math.max(0, innerHeight - 72);
  el.ball.style.top = `${clamp(ratio * maxTop, 12, Math.max(12, maxTop))}px`;
}

function positionPanel() {
  const vw = innerWidth;
  const vh = innerHeight;
  const w = Math.min(400, Math.max(300, vw - 120));
  const h = Math.min(520, Math.max(360, vh - 40));

  el.panel.style.width = `${w}px`;
  el.panel.style.height = `${h}px`;

  const br = el.ball.getBoundingClientRect();
  const gap = 14;
  let right = vw - br.left + gap;
  right = clamp(right, 8, Math.max(8, vw - w - 8));

  const top = clamp(br.top + br.height / 2 - h / 2, 12, Math.max(12, vh - h - 12));
  el.panel.style.right = `${right}px`;
  el.panel.style.top = `${top}px`;
}

function openPanel(focusSearch = true) {
  positionPanel();
  el.panel.classList.add('open');
  el.ball.classList.add('open');
  el.ball.setAttribute('aria-expanded', 'true');
  if (focusSearch) {
    setTimeout(() => el.search.focus({ preventScroll: true }), 80);
  }
}

function closePanel() {
  closeMenu();
  el.panel.classList.remove('open');
  el.ball.classList.remove('open');
  el.ball.setAttribute('aria-expanded', 'false');
  el.search.blur();
  if (ui.view === 'settings') backToLibrary(false);
}

function togglePanel() {
  if (el.panel.classList.contains('open')) closePanel();
  else openPanel();
}

/* ---------------- 搜索 ---------------- */

function setQuery(q, { focus = false } = {}) {
  ui.query = q;
  ui.selected = null;
  el.search.value = q;
  updateSearchUI();
  renderGrid();
  el.panelBody.scrollTop = 0;
  if (focus) el.search.focus();
}

function clearSearch() {
  setQuery('', { focus: true });
}

el.search.addEventListener('input', () => {
  ui.query = el.search.value;
  ui.selected = null;
  updateSearchUI();
  renderGrid();
  el.panelBody.scrollTop = 0;
});

el.search.addEventListener('keydown', (e) => {
  if (e.isComposing) return;
  if (e.key === 'Enter') {
    e.preventDefault();
    const item = getItem(ui.selected) || visibleItems()[0];
    if (item) launchItem(item);
  } else if (e.key === 'Escape') {
    e.preventDefault();
    if (ui.query) clearSearch();
    else closePanel();
  }
});

el.clearSearch.addEventListener('click', () => {
  clearSearch();
});

/* ---------------- 分类切换与菜单 ---------------- */

el.tabs.addEventListener('click', (e) => {
  const tab = e.target.closest('.tab');
  if (!tab) return;
  state.activeCat = tab.dataset.cat;
  ui.query = '';
  el.search.value = '';
  ui.selected = null;
  updateSearchUI();
  renderTabs();
  renderGrid();
  el.panelBody.scrollTop = 0;
});

el.tabs.addEventListener('dblclick', (e) => {
  const tab = e.target.closest('.tab');
  if (!tab) return;
  const cat = state.categories.find((c) => c.id === tab.dataset.cat);
  if (cat) renameCategory(cat);
});

el.tabs.addEventListener('contextmenu', (e) => {
  const tab = e.target.closest('.tab');
  if (!tab) return;
  e.preventDefault();
  const cat = state.categories.find((c) => c.id === tab.dataset.cat);
  if (!cat) return;
  showMenu(e.clientX, e.clientY, [
    { icon: 'rename', label: '重命名分类', action: () => renameCategory(cat) },
    { icon: 'trash', label: '删除分类', danger: true, action: () => deleteCategory(cat) },
  ]);
});

el.tabs.addEventListener('dragover', (e) => {
  if (hasFiles(e)) return;
  const tab = e.target.closest('.tab');
  if (!tab || !ui.dragItemId) return;
  e.preventDefault();
  $$('.tab.drop-target').forEach((t) => t.classList.remove('drop-target'));
  tab.classList.add('drop-target');
});

el.tabs.addEventListener('dragleave', () => {
  $$('.tab.drop-target').forEach((t) => t.classList.remove('drop-target'));
});

el.tabs.addEventListener('drop', (e) => {
  if (hasFiles(e)) return;
  const tab = e.target.closest('.tab');
  if (!tab) return;
  e.preventDefault();
  e.stopPropagation();
  const id = e.dataTransfer.getData('text/x-deskbox-id') || ui.dragItemId;
  if (id) {
    moveItem(id, tab.dataset.cat, null);
    state.activeCat = tab.dataset.cat;
    ui.query = '';
    el.search.value = '';
    updateSearchUI();
    renderTabs();
    renderGrid();
    toast(`已移动到「${catName(tab.dataset.cat)}」`);
  }
  $$('.tab.drop-target').forEach((t) => t.classList.remove('drop-target'));
});

/* ---------------- 网格交互 ---------------- */

el.grid.addEventListener('click', (e) => {
  const tile = e.target.closest('.tile');
  if (!tile) return;
  if (Date.now() - ui.dragEndedAt < 250) return;
  const item = getItem(tile.dataset.id);
  if (item) launchItem(item);
});

el.grid.addEventListener('contextmenu', (e) => {
  const tile = e.target.closest('.tile');
  if (!tile) return;
  e.preventDefault();
  const item = getItem(tile.dataset.id);
  if (!item) return;
  ui.selected = item.id;
  renderGrid();
  showItemMenu(item, e.clientX, e.clientY);
});

function clearDropTargets() {
  $$('.tile.drop-target').forEach((t) => t.classList.remove('drop-target'));
  $$('.tab.drop-target').forEach((t) => t.classList.remove('drop-target'));
}

el.grid.addEventListener('dragstart', (e) => {
  const tile = e.target.closest('.tile');
  if (!tile) return;
  const item = getItem(tile.dataset.id);
  if (!item) return;
  ui.dragItemId = item.id;
  tile.classList.add('dragging');
  e.dataTransfer.effectAllowed = 'move';
  e.dataTransfer.setData('text/x-deskbox-id', item.id);
  e.dataTransfer.setData('text/plain', item.name);
});

el.grid.addEventListener('dragend', () => {
  ui.dragItemId = null;
  ui.dragEndedAt = Date.now();
  $$('.tile.dragging').forEach((t) => t.classList.remove('dragging'));
  clearDropTargets();
  el.panel.classList.remove('drag-over');
});

el.grid.addEventListener('dragover', (e) => {
  if (hasFiles(e)) return;
  const tile = e.target.closest('.tile');
  if (!tile || !ui.dragItemId || tile.dataset.id === ui.dragItemId) return;
  e.preventDefault();
  clearDropTargets();
  tile.classList.add('drop-target');
});

el.grid.addEventListener('drop', (e) => {
  if (hasFiles(e)) return;
  const tile = e.target.closest('.tile');
  const id = e.dataTransfer.getData('text/x-deskbox-id') || ui.dragItemId;
  if (!id) return;
  e.preventDefault();
  e.stopPropagation();
  if (tile && tile.dataset.id !== id) {
    const target = getItem(tile.dataset.id);
    if (target) moveItem(id, target.cat, target.id);
  } else if (!tile) {
    moveItem(id, state.activeCat, null);
  }
  ui.dragEndedAt = Date.now();
  clearDropTargets();
  $$('.tile.dragging').forEach((t) => t.classList.remove('dragging'));
});

/* ---------------- 外部拖入 / 文件选择 ---------------- */

el.panel.addEventListener('dragover', (e) => {
  if (!hasFiles(e)) return;
  e.preventDefault();
  e.dataTransfer.dropEffect = 'copy';
  el.panel.classList.add('drag-over');
});

el.panel.addEventListener('dragleave', (e) => {
  if (!e.relatedTarget || !el.panel.contains(e.relatedTarget)) {
    el.panel.classList.remove('drag-over');
  }
});

el.panel.addEventListener('drop', (e) => {
  if (!hasFiles(e)) return;
  e.preventDefault();
  el.panel.classList.remove('drag-over');
  if (e.dataTransfer.files && e.dataTransfer.files.length) {
    addExternalFiles(e.dataTransfer.files);
  }
});

el.filePicker.addEventListener('change', () => {
  const files = Array.from(el.filePicker.files || []);
  el.filePicker.value = '';
  if (files.length) addExternalFiles(files);
});

function addExternalFiles(files) {
  const allowed = ['lnk', 'url', 'exe'];
  const accepted = files.filter((f) => allowed.includes(extOf(f.name)));
  if (!accepted.length) {
    toast('只支持 .lnk / .url / .exe 文件');
    return;
  }

  const cat = state.categories.some((c) => c.id === state.activeCat)
    ? state.activeCat
    : state.categories[0].id;
  let added = 0;

  for (const f of accepted) {
    const name = baseName(f.name).trim() || '未命名';
    if (state.items.some((i) => i.cat === cat && i.name === name)) continue;
    const ext = extOf(f.name);
    state.items.push({
      id: uid(),
      cat,
      name,
      icon: ext === 'url' ? 'globe' : ext === 'exe' ? 'terminal' : 'app',
      pal: pickPal(name),
    });
    added++;
  }

  if (added) {
    state.activeCat = cat;
    ui.query = '';
    el.search.value = '';
    updateSearchUI();
    save();
    renderAll();
    el.panelBody.scrollTop = 0;
    toast(`已添加 ${added} 个项目到「${catName(cat)}」`);
  } else {
    toast('这些项目已经在当前分类中');
  }
}

/* ---------------- 条目操作 ---------------- */

function launchItem(item) {
  if (!item) return;
  toast(`已启动「${item.name}」 · 原型演示，不会真的运行`);
  if (state.collapseOnLaunch) closePanel();
}

function renameItem(item) {
  promptDialog({
    title: '重命名',
    label: '显示名称',
    value: item.name,
    confirmText: '保存',
    onConfirm: (v) => {
      item.name = v;
      save();
      renderGrid();
      toast('已重命名');
    },
  });
}

function openIconPicker(item) {
  let selIcon = item.icon;
  let selPal = item.pal;
  const iconKeys = ['chat', 'globe', 'code', 'folder', 'terminal', 'music', 'mail', 'calendar',
    'camera', 'calc', 'archive', 'note', 'palette', 'clock', 'gamepad', 'activity', 'sparkle', 'shield'];

  const card = openModal({
    title: '更换图标',
    subtitle: '选择一个图标与配色，实时预览',
    body: `
      <div class="icon-preview-row">
        <div class="icon-preview" id="ipPreview" style="${palStyle(selPal)}">${icon(selIcon)}</div>
        <div><div class="preview-name">${esc(item.name)}</div><div class="set-desc">实时预览</div></div>
      </div>
      <div class="icon-picker-grid">
        ${iconKeys.map((k) => `<button class="icon-choice${k === selIcon ? ' active' : ''}" data-icon="${k}" type="button" title="${k}">${icon(k)}</button>`).join('')}
      </div>
      <div class="form-label">配色</div>
      <div class="palette-row">
        ${PAL_KEYS.map((k) => `<button class="palette-choice${k === selPal ? ' active' : ''}" data-pal="${k}" type="button" title="${k}" style="background:linear-gradient(145deg,${PALETTES[k][0]},${PALETTES[k][1]})"></button>`).join('')}
      </div>`,
    footer: '<button class="btn ghost" data-cancel type="button">取消</button><button class="btn primary" data-ok type="button">应用</button>',
  });

  const preview = card.querySelector('#ipPreview');

  card.addEventListener('click', (e) => {
    const ib = e.target.closest('[data-icon]');
    if (ib) {
      selIcon = ib.dataset.icon;
      card.querySelectorAll('[data-icon]').forEach((x) => x.classList.toggle('active', x === ib));
      preview.innerHTML = icon(selIcon);
    }
    const pb = e.target.closest('[data-pal]');
    if (pb) {
      selPal = pb.dataset.pal;
      card.querySelectorAll('[data-pal]').forEach((x) => x.classList.toggle('active', x === pb));
      preview.style.setProperty('--a', pal(selPal)[0]);
      preview.style.setProperty('--b', pal(selPal)[1]);
    }
  });

  card.querySelector('[data-ok]').addEventListener('click', () => {
    item.icon = selIcon;
    item.pal = selPal;
    save();
    closeModal();
    renderGrid();
    toast('图标已更新');
  });
  card.querySelector('[data-cancel]').addEventListener('click', closeModal);
}

function moveItem(itemId, toCat, beforeId) {
  const idx = state.items.findIndex((i) => i.id === itemId);
  if (idx < 0) return;
  if (!state.categories.some((c) => c.id === toCat)) return;

  const [item] = state.items.splice(idx, 1);
  item.cat = toCat;

  if (beforeId && beforeId !== itemId) {
    const ti = state.items.findIndex((i) => i.id === beforeId);
    if (ti >= 0) state.items.splice(ti, 0, item);
    else state.items.push(item);
  } else {
    let last = -1;
    state.items.forEach((it, i) => { if (it.cat === toCat) last = i; });
    if (last >= 0) state.items.splice(last + 1, 0, item);
    else state.items.push(item);
  }

  save();
  renderGrid();
  renderTabs();
  ui.selected = item.id;
  renderGrid();
}

function restoreItem(item) {
  state.items = state.items.filter((i) => i.id !== item.id);
  if (ui.selected === item.id) ui.selected = null;
  save();
  renderAll();
  toast(`「${item.name}」已还原到桌面（原型演示）`);
}

function deleteItem(item) {
  state.items = state.items.filter((i) => i.id !== item.id);
  if (ui.selected === item.id) ui.selected = null;
  save();
  renderAll();
  toast(`「${item.name}」已移至回收站（原型演示）`, 'trash');
}

/* ---------------- 分类操作 ---------------- */

function newCategory() {
  promptDialog({
    title: '新建分类',
    subtitle: '分类会以独立文件夹的形式存放快捷方式',
    label: '分类名称',
    placeholder: '例如：设计、学习、影音',
    confirmText: '创建',
    onConfirm: (name) => {
      const cat = { id: `c_${Date.now().toString(36)}`, name };
      state.categories.push(cat);
      state.activeCat = cat.id;
      ui.query = '';
      el.search.value = '';
      updateSearchUI();
      save();
      renderAll();
      el.panelBody.scrollTop = 0;
      toast(`分类「${name}」已创建`);
    },
  });
}

function renameCategory(cat) {
  promptDialog({
    title: '重命名分类',
    label: '分类名称',
    value: cat.name,
    confirmText: '保存',
    onConfirm: (name) => {
      cat.name = name;
      save();
      renderAll();
      toast('分类已重命名');
    },
  });
}

function deleteCategory(cat) {
  const others = state.categories.filter((c) => c.id !== cat.id);
  if (!others.length) {
    toast('至少需要保留一个分类');
    return;
  }
  const fallback = others.find((c) => c.id === 'c_common') || others[0];
  const count = state.items.filter((i) => i.cat === cat.id).length;

  confirmDialog({
    title: `删除分类「${cat.name}」？`,
    message: count
      ? `分类中的 ${count} 个项目将移动到「${fallback.name}」，不会丢失。`
      : '这个分类里没有项目。',
    confirmText: '删除分类',
    onConfirm: () => {
      state.items.forEach((i) => { if (i.cat === cat.id) i.cat = fallback.id; });
      state.categories = others;
      state.activeCat = fallback.id;
      ui.selected = null;
      save();
      renderAll();
      toast('分类已删除');
    },
  });
}

/* ---------------- 菜单 ---------------- */

function showMenu(x, y, entries) {
  closeMenu();

  const menu = document.createElement('div');
  menu.className = 'menu';
  menu.setAttribute('role', 'menu');
  menu.innerHTML = entries.map((e, i) => {
    if (e.sep) return '<div class="menu-sep"></div>';
    return `<button class="menu-item${e.danger ? ' danger' : ''}" type="button" role="menuitem" data-i="${i}">
      ${e.icon ? icon(e.icon) : '<span class="ico"></span>'}
      <span class="label">${esc(e.label)}</span>
      ${e.checked ? '<span class="check">✓</span>' : ''}
      ${e.submenu ? '<span class="arrow">›</span>' : ''}
    </button>`;
  }).join('');

  el.menuLayer.appendChild(menu);

  const r = menu.getBoundingClientRect();
  let left = x;
  let top = y;
  if (left + r.width > innerWidth - 8) left = x - r.width;
  if (top + r.height > innerHeight - 8) top = innerHeight - r.height - 8;
  menu.style.left = `${Math.max(8, left)}px`;
  menu.style.top = `${Math.max(8, top)}px`;

  menu.addEventListener('click', (e) => {
    const btn = e.target.closest('.menu-item');
    if (!btn || btn.disabled) return;
    const entry = entries[Number(btn.dataset.i)];
    if (!entry) return;

    if (entry.submenu) {
      const sub = entry.submenu();
      if (!sub.length) {
        closeMenu();
        toast('没有其他分类');
        return;
      }
      const rect = btn.getBoundingClientRect();
      showMenu(rect.right - 4, rect.top - 4, sub);
      return;
    }

    closeMenu();
    if (entry.action) entry.action();
  });

  openMenuEl = menu;
}

function closeMenu() {
  if (openMenuEl) {
    openMenuEl.remove();
    openMenuEl = null;
  }
  if (el.menuLayer.childElementCount) el.menuLayer.innerHTML = '';
}

function showItemMenu(item, x, y) {
  showMenu(x, y, [
    { icon: 'external', label: '打开', action: () => launchItem(item) },
    { icon: 'shield', label: '以管理员身份运行', action: () => toast(`已请求管理员权限 · ${item.name}`) },
    { icon: 'folder', label: '打开所在位置', action: () => toast('已在资源管理器中定位（原型演示）') },
    { sep: true },
    { icon: 'rename', label: '重命名', action: () => renameItem(item) },
    { icon: 'crop', label: '更换图标', action: () => openIconPicker(item) },
    {
      icon: 'move',
      label: '移动到分类',
      submenu: () => state.categories
        .filter((c) => c.id !== item.cat)
        .map((c) => ({
          icon: 'folder',
          label: c.name,
          action: () => {
            moveItem(item.id, c.id, null);
            toast(`已移动到「${c.name}」`);
          },
        })),
    },
    { sep: true },
    { icon: 'monitor', label: '还原到桌面', action: () => restoreItem(item) },
    { icon: 'trash', label: '删除（回收站）', danger: true, action: () => deleteItem(item) },
  ]);
}

function showBallMenu(x, y) {
  showMenu(x, y, [
    { icon: 'grid', label: '打开面板', action: () => openPanel() },
    { sep: true },
    {
      icon: 'monitor',
      label: '隐藏桌面图标',
      checked: !!state.hideDesktopIcons,
      action: () => setDesktopIcons(!state.hideDesktopIcons),
    },
    {
      icon: 'power',
      label: '开机自启',
      checked: !!state.autoStart,
      action: () => {
        state.autoStart = !state.autoStart;
        save();
        if (ui.view === 'settings') renderSettings();
        toast(state.autoStart ? '已开启开机自启' : '已关闭开机自启');
      },
    },
    { sep: true },
    { icon: 'gear', label: '设置', action: () => openSettings() },
    { icon: 'close', label: '退出（原型）', action: () => toast('原型不退出：关闭网页即可') },
  ]);
}

/* ---------------- 设置 ---------------- */

function openSettings() {
  ui.view = 'settings';
  el.libraryView.hidden = true;
  el.settingsView.hidden = false;
  renderSettings();
  openPanel(false);
}

function backToLibrary(focusSearch = true) {
  ui.view = 'library';
  el.settingsView.hidden = true;
  el.libraryView.hidden = false;
  if (focusSearch) el.search.focus({ preventScroll: true });
}

function renderSettings() {
  if (ui.view !== 'settings') return;
  el.settingsBody.innerHTML = `
    <div class="set-section">常规</div>
    <div class="set-row">
      <div class="set-main">
        <div class="set-title">开机自启</div>
        <div class="set-desc">登录 Windows 后自动运行，只显示悬浮球</div>
      </div>
      <button class="switch${state.autoStart ? ' on' : ''}" type="button" data-setting="autoStart" aria-label="开机自启" aria-pressed="${!!state.autoStart}"></button>
    </div>
    <div class="set-row">
      <div class="set-main">
        <div class="set-title">全局热键</div>
        <div class="set-desc">随时呼出收纳面板</div>
      </div>
      <button class="key-cap" type="button" data-action="hotkey">Ctrl + Alt + D</button>
    </div>
    <div class="set-row">
      <div class="set-main">
        <div class="set-title">隐藏桌面图标</div>
        <div class="set-desc">隐藏所有桌面项目，包括文件和回收站</div>
      </div>
      <button class="switch${state.hideDesktopIcons ? ' on' : ''}" type="button" data-setting="hideDesktopIcons" aria-label="隐藏桌面图标" aria-pressed="${!!state.hideDesktopIcons}"></button>
    </div>
    <div class="set-row">
      <div class="set-main">
        <div class="set-title">启动后收起面板</div>
        <div class="set-desc">启动程序后自动关闭面板，保持桌面清爽</div>
      </div>
      <button class="switch${state.collapseOnLaunch ? ' on' : ''}" type="button" data-setting="collapseOnLaunch" aria-label="启动后收起面板" aria-pressed="${!!state.collapseOnLaunch}"></button>
    </div>

    <div class="set-section">外观</div>
    <div class="set-row">
      <div class="set-main">
        <div class="set-title">主题</div>
        <div class="set-desc">当前：${THEME_LABEL[state.theme]}</div>
      </div>
      <div class="segmented" role="group" aria-label="主题">
        <button type="button" data-theme-value="system" class="${state.theme === 'system' ? 'active' : ''}">跟随</button>
        <button type="button" data-theme-value="light" class="${state.theme === 'light' ? 'active' : ''}">浅色</button>
        <button type="button" data-theme-value="dark" class="${state.theme === 'dark' ? 'active' : ''}">深色</button>
      </div>
    </div>

    <div class="set-section">数据</div>
    <div class="set-row clickable" data-action="openData">
      <div class="set-main">
        <div class="set-title">打开数据目录</div>
        <div class="set-desc">data · 快捷方式、配置与图标缓存</div>
      </div>
      <span class="set-value">${icon('chevron')}</span>
    </div>
    <div class="set-row clickable" data-action="restoreIcons">
      <div class="set-main">
        <div class="set-title">恢复桌面图标</div>
        <div class="set-desc">立即让桌面上的所有项目重新显示</div>
      </div>
      <span class="set-value">${icon('external')}</span>
    </div>

    <div class="set-section">关于</div>
    <div class="about-box">
      <b>DeskBox 桌面盒</b> · v0.1 交互原型<br>
      这是一个纯前端演示，不会移动真实文件或修改系统设置。<br>
      正式版将使用 WPF 原生实现，常驻内存更低。
    </div>
  `;
}

el.settingsBody.addEventListener('click', (e) => {
  const sw = e.target.closest('[data-setting]');
  if (sw) {
    const key = sw.dataset.setting;
    state[key] = !state[key];
    save();
    if (key === 'hideDesktopIcons') {
      updateDesktopIcons();
      updateDesktopToggle();
      toast(state.hideDesktopIcons ? '桌面图标已隐藏' : '桌面图标已恢复');
    } else if (key === 'autoStart') {
      toast(state.autoStart ? '已开启开机自启' : '已关闭开机自启');
    } else if (key === 'collapseOnLaunch') {
      toast(state.collapseOnLaunch ? '启动后将收起面板' : '启动后保持面板');
    }
    renderSettings();
    return;
  }

  const seg = e.target.closest('[data-theme-value]');
  if (seg) {
    state.theme = seg.dataset.themeValue;
    save();
    applyTheme();
    renderSettings();
    toast(`主题：${THEME_LABEL[state.theme]}`);
    return;
  }

  const act = e.target.closest('[data-action]');
  if (!act) return;
  const action = act.dataset.action;
  if (action === 'hotkey') toast('热键修改将在正式版提供');
  else if (action === 'openData') toast('正式版会打开 data 目录（原型演示）');
  else if (action === 'restoreIcons') setDesktopIcons(false);
});

el.backBtn.addEventListener('click', () => backToLibrary());

/* ---------------- 模态框 ---------------- */

function openModal({ title = '', subtitle = '', body = '', footer = '', className = '', onMount = null }) {
  el.modalLayer.innerHTML = `
    <div class="modal-layer">
      <div class="modal-backdrop" data-close></div>
      <div class="modal-card ${className}" role="dialog" aria-modal="true" aria-label="${esc(title || '对话框')}">
        ${title ? `<div class="modal-head"><h2 class="modal-title">${esc(title)}</h2>${subtitle ? `<p class="modal-sub">${subtitle}</p>` : ''}</div>` : ''}
        <div class="modal-body">${body}</div>
        ${footer ? `<div class="modal-foot">${footer}</div>` : ''}
      </div>
    </div>`;

  const card = el.modalLayer.querySelector('.modal-card');
  const backdrop = el.modalLayer.querySelector('.modal-backdrop');
  if (backdrop) backdrop.addEventListener('click', closeModal);
  if (onMount) onMount(card);
  return card;
}

function closeModal() {
  el.modalLayer.innerHTML = '';
  wizard = null;
}

function promptDialog({ title, subtitle = '', label, value = '', placeholder = '', confirmText = '确定', onConfirm }) {
  const card = openModal({
    title,
    subtitle,
    body: `<label class="form-label" for="dlgInput">${esc(label)}</label>
      <input class="text-input" id="dlgInput" type="text" value="${esc(value)}" placeholder="${esc(placeholder)}" autocomplete="off" spellcheck="false">`,
    footer: `<button class="btn ghost" type="button" data-cancel>取消</button><button class="btn primary" type="button" data-ok>${esc(confirmText)}</button>`,
  });

  const input = card.querySelector('#dlgInput');
  const ok = () => {
    const v = input.value.trim();
    if (!v) { input.focus(); return; }
    closeModal();
    onConfirm(v);
  };

  card.querySelector('[data-ok]').addEventListener('click', ok);
  card.querySelector('[data-cancel]').addEventListener('click', closeModal);
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') { e.preventDefault(); ok(); }
  });

  setTimeout(() => { input.focus(); input.select(); }, 40);
}

function confirmDialog({ title, message, confirmText = '确定', onConfirm }) {
  const card = openModal({
    title,
    body: `<div style="font-size:12.5px;line-height:1.65;color:var(--text-2);padding:2px 0 4px">${message}</div>`,
    footer: `<button class="btn ghost" type="button" data-cancel>取消</button><button class="btn primary" type="button" data-ok>${esc(confirmText)}</button>`,
  });
  card.querySelector('[data-ok]').addEventListener('click', () => { closeModal(); onConfirm(); });
  card.querySelector('[data-cancel]').addEventListener('click', closeModal);
}

/* ---------------- 首次引导 ---------------- */

function openWizard() {
  closeMenu();
  wizard = {
    step: 0,
    selected: new Set(SCAN_ITEMS.map((s) => s.id)),
    hideIcons: true,
    autoStart: true,
    hotkey: true,
  };
  openModal({
    className: 'wizard-card',
    body: '<div id="wizBody"></div>',
    footer: '<span></span>',
  });
  renderWizard();
}

function closeWizard() {
  wizard = null;
  closeModal();
}

function renderWizard() {
  const body = $('#wizBody');
  const foot = el.modalLayer.querySelector('.modal-foot');
  if (!body || !foot || !wizard) return;

  const step = wizard.step;

  if (step === 0) {
    body.innerHTML = `
      <div class="wiz-hero">
        <div class="wiz-logo"><span><i></i><i></i><i></i><i></i></span></div>
        <h2>把桌面，收进一个盒子里</h2>
        <p>桌面盒会把快捷方式安全地收纳到分类中，桌面上只留一张干净的壁纸。</p>
        <div class="wiz-points">
          <div class="wiz-point">${icon('check')}<div><b>自动扫描</b>　只挑选快捷方式，不动普通文件</div></div>
          <div class="wiz-point">${icon('shield')}<div><b>随时还原</b>　右键即可一键放回桌面</div></div>
          <div class="wiz-point">${icon('bolt')}<div><b>轻量常驻</b>　空闲时不占用 CPU</div></div>
        </div>
      </div>`;
    foot.innerHTML = `
      <button class="btn ghost" type="button" data-wiz-skip>跳过</button>
      <button class="btn primary" type="button" data-wiz-next>开始扫描桌面</button>`;
    return;
  }

  if (step === 1) {
    const n = wizard.selected.size;
    body.innerHTML = `
      <div class="scan-toolbar">
        <span>找到 ${SCAN_ITEMS.length} 个快捷方式</span>
        <button class="link-btn" type="button" data-wiz-selectall>${n === SCAN_ITEMS.length ? '取消全选' : '全选'}</button>
      </div>
      <div class="scan-list">
        ${SCAN_ITEMS.map((s) => `
          <div class="check-row${wizard.selected.has(s.id) ? ' checked' : ''}" data-wiz-item="${s.id}">
            <span class="check-box"></span>
            <span class="mini-icon" style="${palStyle(s.pal)}">${icon(s.icon)}</span>
            <span class="row-name">${esc(s.name)}</span>
            <span class="row-meta">${esc(s.loc)}</span>
          </div>`).join('')}
      </div>
      <div class="warn-box">${icon('shield')}<div>只移动勾选的快捷方式。普通文件、文件夹不会被动。</div></div>`;
    foot.innerHTML = `
      <button class="btn ghost" type="button" data-wiz-back>上一步</button>
      <button class="btn primary" type="button" data-wiz-next>下一步 · ${n}</button>`;
    return;
  }

  if (step === 2) {
    body.innerHTML = `
      <div class="scan-toolbar"><span>收纳选项</span><span>可随时在设置中修改</span></div>
      <div class="opt-row">
        <div class="opt-main">
          <div class="opt-title">收纳后隐藏桌面图标</div>
          <div class="opt-desc">桌面只保留壁纸。之后可从悬浮球右键菜单随时恢复。</div>
        </div>
        <button class="switch${wizard.hideIcons ? ' on' : ''}" type="button" data-wiz-opt="hideIcons" aria-label="隐藏桌面图标"></button>
      </div>
      <div class="opt-row">
        <div class="opt-main">
          <div class="opt-title">开机自动启动</div>
          <div class="opt-desc">确保隐藏桌面图标后，随时都能呼出桌面盒。</div>
        </div>
        <button class="switch${wizard.autoStart ? ' on' : ''}" type="button" data-wiz-opt="autoStart" aria-label="开机自启"></button>
      </div>
      <div class="opt-row">
        <div class="opt-main">
          <div class="opt-title">启用全局热键</div>
          <div class="opt-desc">在任何界面按 Ctrl + Alt + D 呼出面板。</div>
        </div>
        <button class="switch${wizard.hotkey ? ' on' : ''}" type="button" data-wiz-opt="hotkey" aria-label="全局热键"></button>
      </div>
      <div class="warn-box">${icon('shield')}<div>隐藏桌面图标会同时隐藏桌面上的<b>所有文件和回收站</b>，不只是快捷方式。桌面右键 → 查看 → 显示桌面图标 也能恢复。</div></div>`;
    foot.innerHTML = `
      <button class="btn ghost" type="button" data-wiz-back>上一步</button>
      <button class="btn primary" type="button" data-wiz-start>开始收纳</button>`;
    return;
  }

  if (step === 3) {
    const selected = SCAN_ITEMS.filter((s) => wizard.selected.has(s.id));
    body.innerHTML = `
      <div class="scan-toolbar"><span>正在收纳</span><span id="wizStatus">0 / ${selected.length}</span></div>
      <div class="progress-track"><div class="progress-bar" id="wizBar" style="width:0%"></div></div>
      <div class="scan-list" id="wizProgressList">
        ${selected.map((s) => `
          <div class="check-row" data-wiz-prog="${s.id}">
            <span class="check-box"></span>
            <span class="mini-icon" style="${palStyle(s.pal)}">${icon(s.icon)}</span>
            <span class="row-name">${esc(s.name)}</span>
            <span class="row-meta">等待中</span>
          </div>`).join('')}
      </div>`;
    foot.innerHTML = '<button class="btn" type="button" disabled>正在收纳…</button>';
    return;
  }

  /* step 4：完成 */
  const count = wizard.selected.size;
  body.innerHTML = `
    <div class="done-wrap">
      <div class="done-ico">${icon('check')}</div>
      <h3>桌面清爽了</h3>
      <p>已收纳 ${count} 个快捷方式${wizard.hideIcons ? '，桌面图标已隐藏' : ''}。<br>点击屏幕边缘的悬浮球，随时打开桌面盒。</p>
    </div>`;
  foot.innerHTML = '<button class="btn primary" type="button" data-wiz-finish>完成</button>';
}

function startWizardMove() {
  if (!wizard) return;
  wizard.step = 3;
  renderWizard();

  const selected = SCAN_ITEMS.filter((s) => wizard.selected.has(s.id));
  const total = selected.length;
  let i = 0;

  const tick = () => {
    if (!wizard || wizard.step !== 3 || !$('#wizBody')) return;

    if (i < total) {
      const row = document.querySelector(`[data-wiz-prog="${selected[i].id}"]`);
      if (row) {
        row.classList.add('checked');
        const meta = row.querySelector('.row-meta');
        if (meta) meta.textContent = '已收纳';
      }
      i++;
      const bar = $('#wizBar');
      const status = $('#wizStatus');
      if (bar) bar.style.width = `${(i / total) * 100}%`;
      if (status) status.textContent = `${i} / ${total}`;
      setTimeout(tick, 110);
    } else {
      applyWizardResult(selected);
      setTimeout(() => {
        if (!wizard || !$('#wizBody')) return;
        wizard.step = 4;
        renderWizard();
      }, 420);
    }
  };

  if (total) setTimeout(tick, 120);
  else setTimeout(() => {
    applyWizardResult(selected);
    if (!wizard) return;
    wizard.step = 4;
    renderWizard();
  }, 200);
}

function applyWizardResult(selected) {
  let added = 0;
  const target = state.categories[0].id;
  for (const s of selected) {
    if (state.items.some((i) => i.name === s.name)) continue;
    state.items.push({ id: uid(), cat: target, name: s.name, icon: s.icon, pal: s.pal });
    added++;
  }
  state.hideDesktopIcons = wizard.hideIcons;
  state.autoStart = wizard.autoStart;
  state.hotkeyEnabled = wizard.hotkey;
  state.wizardDone = true;
  state.activeCat = target;
  ui.query = '';
  el.search.value = '';
  updateSearchUI();
  save();
  renderAll();
  el.panelBody.scrollTop = 0;
}

el.modalLayer.addEventListener('click', (e) => {
  if (!wizard) return;

  if (e.target.closest('[data-wiz-skip]')) {
    closeWizard();
    return;
  }
  if (e.target.closest('[data-wiz-finish]')) {
    closeWizard();
    openPanel(false);
    toast('收纳完成 · 点击悬浮球随时打开');
    return;
  }
  if (e.target.closest('[data-wiz-next]')) {
    wizard.step = Math.min(2, wizard.step + 1);
    renderWizard();
    return;
  }
  if (e.target.closest('[data-wiz-back]')) {
    wizard.step = Math.max(0, wizard.step - 1);
    renderWizard();
    return;
  }
  if (e.target.closest('[data-wiz-start]')) {
    startWizardMove();
    return;
  }
  if (e.target.closest('[data-wiz-selectall]')) {
    if (wizard.selected.size === SCAN_ITEMS.length) wizard.selected.clear();
    else SCAN_ITEMS.forEach((s) => wizard.selected.add(s.id));
    renderWizard();
    return;
  }

  const itemRow = e.target.closest('[data-wiz-item]');
  if (itemRow) {
    const id = itemRow.dataset.wizItem;
    if (wizard.selected.has(id)) wizard.selected.delete(id);
    else wizard.selected.add(id);
    renderWizard();
    return;
  }

  const opt = e.target.closest('[data-wiz-opt]');
  if (opt) {
    const key = opt.dataset.wizOpt;
    wizard[key] = !wizard[key];
    renderWizard();
  }
});

/* ---------------- 悬浮球 ---------------- */

let ballDrag = null;

el.ball.addEventListener('pointerdown', (e) => {
  if (e.button !== 0) return;
  ballDrag = {
    startY: e.clientY,
    startTop: el.ball.offsetTop,
    moved: false,
    pointerId: e.pointerId,
  };
  try { el.ball.setPointerCapture(e.pointerId); } catch (_) { /* 忽略 */ }
});

el.ball.addEventListener('pointermove', (e) => {
  if (!ballDrag) return;
  const dy = e.clientY - ballDrag.startY;
  if (!ballDrag.moved && Math.abs(dy) > 4) ballDrag.moved = true;
  if (!ballDrag.moved) return;
  const maxTop = Math.max(12, innerHeight - 72);
  const top = clamp(ballDrag.startTop + dy, 12, maxTop);
  el.ball.style.top = `${top}px`;
  if (el.panel.classList.contains('open')) positionPanel();
});

el.ball.addEventListener('pointerup', (e) => {
  if (!ballDrag) return;
  const moved = ballDrag.moved;
  ballDrag = null;
  try { el.ball.releasePointerCapture(e.pointerId); } catch (_) { /* 忽略 */ }
  if (moved) {
    const maxTop = Math.max(1, innerHeight - 72);
    state.ballTop = clamp(el.ball.offsetTop / maxTop, 0, 1);
    save();
  } else {
    togglePanel();
  }
});

el.ball.addEventListener('pointercancel', () => { ballDrag = null; });

el.ball.addEventListener('contextmenu', (e) => {
  e.preventDefault();
  showBallMenu(e.clientX, e.clientY);
});

/* ---------------- 全局事件 ---------------- */

document.addEventListener('pointerdown', (e) => {
  if (e.target.closest('.menu')) return;

  closeMenu();

  if (el.modalLayer.childElementCount) return;
  if (!el.panel.classList.contains('open')) return;
  if (el.panel.contains(e.target)) return;
  if (el.ball.contains(e.target)) return;
  if (el.previewBar.contains(e.target)) return;

  closePanel();
});

document.addEventListener('keydown', (e) => {
  if (e.isComposing) return;

  /* 模态框打开时：只处理 Esc */
  if (el.modalLayer.childElementCount) {
    if (e.key === 'Escape') {
      e.preventDefault();
      closeModal();
    }
    return;
  }

  /* 全局热键 Ctrl + Alt + D */
  if (e.ctrlKey && e.altKey && !e.shiftKey && !e.metaKey && e.key.toLowerCase() === 'd') {
    e.preventDefault();
    togglePanel();
    return;
  }

  const panelOpen = el.panel.classList.contains('open');
  const inField = e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA';

  /* Ctrl + K / Ctrl + F：聚焦搜索 */
  if (panelOpen && e.ctrlKey && !e.altKey && !e.metaKey && ['k', 'f'].includes(e.key.toLowerCase())) {
    e.preventDefault();
    backToLibrary(false);
    el.search.focus();
    el.search.select();
    return;
  }

  /* Ctrl + N：新建分类 */
  if (e.ctrlKey && !e.altKey && !e.metaKey && e.key.toLowerCase() === 'n') {
    e.preventDefault();
    openPanel(false);
    newCategory();
    return;
  }

  if (!panelOpen) return;

  /* Esc：逐层关闭 */
  if (e.key === 'Escape') {
    if (openMenuEl) { closeMenu(); return; }
    if (ui.view === 'settings') { backToLibrary(); return; }
    if (ui.query) { clearSearch(); return; }
    closePanel();
    return;
  }

  /* Ctrl + 1..9 切换分类 */
  if (e.ctrlKey && !e.altKey && !e.metaKey && /^[1-9]$/.test(e.key)) {
    const idx = Number(e.key) - 1;
    if (state.categories[idx]) {
      e.preventDefault();
      if (ui.view === 'settings') backToLibrary(false);
      state.activeCat = state.categories[idx].id;
      ui.query = '';
      el.search.value = '';
      ui.selected = null;
      updateSearchUI();
      renderTabs();
      renderGrid();
    }
    return;
  }

  /* 方向键导航 */
  if (e.key.startsWith('Arrow')) {
    if (inField && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) return;
    e.preventDefault();
    const dx = e.key === 'ArrowLeft' ? -1 : e.key === 'ArrowRight' ? 1 : 0;
    const dy = e.key === 'ArrowUp' ? -1 : e.key === 'ArrowDown' ? 1 : 0;
    if (ui.view !== 'library') backToLibrary(false);
    navigate(dx, dy);
    return;
  }

  /* Enter 启动 */
  if (e.key === 'Enter') {
    if (inField && e.target === el.search) return; /* 搜索框自己处理 */
    e.preventDefault();
    const item = getItem(ui.selected) || visibleItems()[0];
    if (item) launchItem(item);
    return;
  }

  /* F2 重命名 / Delete 删除 */
  if (!inField && e.key === 'F2') {
    e.preventDefault();
    const item = getItem(ui.selected);
    if (item) renameItem(item);
    return;
  }

  if (!inField && e.key === 'Delete') {
    const item = getItem(ui.selected);
    if (item) {
      e.preventDefault();
      deleteItem(item);
    }
    return;
  }

  /* 直接输入：聚焦搜索并带入字符 */
  if (!inField && !e.ctrlKey && !e.altKey && !e.metaKey && e.key.length === 1 && e.key !== ' ') {
    e.preventDefault();
    if (ui.view === 'settings') backToLibrary(false);
    el.search.focus();
    setQuery(el.search.value + e.key, { focus: true });
  }
});

function navigate(dx, dy) {
  const list = visibleItems();
  if (!list.length) return;

  let idx = list.findIndex((i) => i.id === ui.selected);
  if (idx < 0) idx = 0;
  else if (dx) idx = clamp(idx + dx, 0, list.length - 1);
  else if (dy) idx = clamp(idx + dy * 4, 0, list.length - 1);

  ui.selected = list[idx].id;
  renderGrid();
  const tile = el.grid.querySelector(`[data-id="${ui.selected}"]`);
  if (tile) tile.scrollIntoView({ block: 'nearest' });
}

/* ---------------- 顶部按钮 / 预览控制 ---------------- */

el.addBtn.addEventListener('click', () => {
  const r = el.addBtn.getBoundingClientRect();
  showMenu(r.right - 198, r.bottom + 6, [
    { icon: 'folder', label: '新建分类', action: newCategory },
    { icon: 'plus', label: '添加程序…', action: () => el.filePicker.click() },
    { icon: 'monitor', label: '从桌面导入…', action: openWizard },
  ]);
});

el.settingsBtn.addEventListener('click', () => openSettings());

el.themeBtn.addEventListener('click', () => {
  const order = ['system', 'light', 'dark'];
  state.theme = order[(order.indexOf(state.theme) + 1) % order.length];
  save();
  applyTheme();
  if (ui.view === 'settings') renderSettings();
  toast(`主题：${THEME_LABEL[state.theme]}`);
});

el.wizardBtn.addEventListener('click', () => openWizard());

el.resetBtn.addEventListener('click', () => {
  confirmDialog({
    title: '重置原型数据？',
    message: '分类、项目、主题和悬浮球位置都会恢复为默认状态。这个操作只影响本地演示数据。',
    confirmText: '重置',
    onConfirm: () => {
      try { localStorage.removeItem(LS_KEY); } catch (_) { /* 忽略 */ }
      state = defaultState();
      ui.query = '';
      ui.selected = null;
      ui.view = 'library';
      ui.dragItemId = null;
      el.search.value = '';
      el.libraryView.hidden = false;
      el.settingsView.hidden = true;
      closeModal();
      closeMenu();
      positionBall();
      renderDesktopIcons();
      renderAll();
      positionPanel();
      openPanel(false);
      toast('原型数据已重置');
    },
  });
});

el.desktopToggle.addEventListener('change', () => {
  setDesktopIcons(el.desktopToggle.checked);
});

/* ---------------- Toast ---------------- */

function toast(msg, ico = 'check') {
  el.toast.innerHTML = `${icon(ico)}<span>${esc(msg)}</span>`;
  el.toast.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => el.toast.classList.remove('show'), 2000);
}

/* ---------------- 窗口尺寸 ---------------- */

window.addEventListener('resize', () => {
  positionBall();
  if (el.panel.classList.contains('open')) positionPanel();
});

/* ---------------- 启动 ---------------- */

function init() {
  el.ball.setAttribute('aria-expanded', 'false');

  renderDesktopIcons();
  applyTheme();
  renderAll();
  positionBall();
  positionPanel();
  openPanel(false);

  /* 便于截图与演示的可选参数（不影响正常使用） */
  const params = new URLSearchParams(location.search);
  const themeParam = params.get('theme');
  if (themeParam === 'light' || themeParam === 'dark') {
    state.theme = themeParam;
    applyTheme();
  }
  if (params.get('wizard') === '1') {
    setTimeout(openWizard, 120);
  }
  if (params.get('settings') === '1') {
    setTimeout(openSettings, 120);
  }

  if (!state.wizardDone) {
    /* 首次访问给出一个轻提示，不打断操作 */
    setTimeout(() => {
      if (!el.modalLayer.childElementCount) {
        toast('提示：右键悬浮球可隐藏桌面图标', 'monitor');
      }
    }, 1400);
  }
}

init();
