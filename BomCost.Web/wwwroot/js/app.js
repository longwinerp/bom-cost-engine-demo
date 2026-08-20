import { renderTotals, renderWarnings, renderBom, toCsv } from './render.js';

const $ = id => document.getElementById(id);

const ui = {
  status: $('statusLine'),
  partCode: $('partCode'),
  quantity: $('quantity'),
  excludeGroups: $('excludeGroups'),
  methods: $('methods'),
  methodNote: $('methodNote'),
  empty: $('emptyState'),
  body: $('resultBody'),
  totals: $('totals'),
  warnings: $('warnings'),
  warningList: $('warningList'),
  bomBody: $('bomBody'),
  exportBtn: $('exportBtn'),
  themeToggle: $('themeToggle')
};

let meta = null;
let method = 'MainSupplier';
let latest = null;

// 請求序號。快速連續切換條件時會有多個請求同時在飛，
// 若不記序號，先送出的舊請求可能後回來並蓋掉新結果。
let requestId = 0;

// ── 主題 ───────────────────────────────────────────────────────────
const saved = localStorage.getItem('theme');
if (saved) document.documentElement.dataset.theme = saved;

ui.themeToggle.addEventListener('click', () => {
  const next = document.documentElement.dataset.theme === 'light' ? 'dark' : 'light';
  document.documentElement.dataset.theme = next;
  localStorage.setItem('theme', next);
});

// ── 初始化 ─────────────────────────────────────────────────────────
async function init() {
  const res = await fetch('/api/meta');
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  meta = await res.json();

  ui.status.textContent =
    `本位幣 ${meta.baseCurrency}　·　${meta.methods.length} 種計價方式　·　示範資料（虛構）`;

  ui.partCode.replaceChildren(...meta.roots.map(r => {
    const opt = document.createElement('option');
    opt.value = r.partCode;
    opt.textContent = `${r.partCode}　${r.label}`;
    return opt;
  }));

  ui.methods.replaceChildren(...meta.methods.map(m => {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'method';
    btn.dataset.value = m.value;
    btn.textContent = m.label;
    btn.addEventListener('click', () => {
      method = m.value;
      syncMethods();
      load();
    });
    return btn;
  }));

  // 網址 hash 可指定條件，方便把特定畫面分享給別人。
  const hash = new URLSearchParams(location.hash.slice(1));
  if (hash.get('theme')) document.documentElement.dataset.theme = hash.get('theme');
  if (hash.get('method') && meta.methods.some(m => m.value === hash.get('method'))) method = hash.get('method');
  if (hash.get('part')) ui.partCode.value = hash.get('part');
  if (hash.get('qty')) ui.quantity.value = hash.get('qty');
  if (hash.get('groups') === '0') ui.excludeGroups.checked = false;

  syncMethods();
  await load();
}

function syncMethods() {
  ui.methods.querySelectorAll('button').forEach(b =>
    b.classList.toggle('active', b.dataset.value === method));
  ui.methodNote.textContent = meta.methods.find(m => m.value === method)?.note ?? '';
}

// ── 試算 ───────────────────────────────────────────────────────────
async function load() {
  const id = ++requestId;

  const params = new URLSearchParams({
    partCode: ui.partCode.value,
    method,
    quantity: ui.quantity.value || '1',
    excludeDuplicateGroups: ui.excludeGroups.checked
  });

  try {
    const res = await fetch(`/api/cost?${params}`);
    if (id !== requestId) return;          // 已有更新的請求送出，這份結果作廢

    if (!res.ok) {
      const body = await res.json().catch(() => ({}));
      throw new Error(body.message ?? `HTTP ${res.status}`);
    }

    const result = await res.json();
    if (id !== requestId) return;
    show(result);
  } catch (err) {
    if (id !== requestId) return;

    ui.empty.hidden = false;
    ui.body.hidden = true;
    ui.empty.replaceChildren(Object.assign(document.createElement('p'), {
      textContent: `試算失敗：${err.message}`
    }));
  }
}

function show(result) {
  latest = result;
  ui.empty.hidden = true;
  ui.body.hidden = false;

  renderTotals(ui.totals, result);
  renderBom(ui.bomBody, result.lines);

  ui.warnings.hidden = result.warnings.length === 0;
  if (result.warnings.length) renderWarnings(ui.warningList, result.warnings);
}

// ── 匯出 ───────────────────────────────────────────────────────────
ui.exportBtn.addEventListener('click', () => {
  if (!latest) return;

  const blob = new Blob([toCsv(latest)], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = `BOM成本_${latest.header.partCode}_${method}.csv`;
  a.click();
  URL.revokeObjectURL(url);
});

[ui.partCode, ui.quantity, ui.excludeGroups].forEach(x =>
  x.addEventListener('change', load));

init().catch(err => {
  ui.status.textContent = `初始化失敗：${err.message}`;
});
