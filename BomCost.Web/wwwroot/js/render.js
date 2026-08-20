/** 成本結果的呈現。純 DOM 操作，沒有樣板引擎。 */

const RESOURCE_LABEL = {
  Assembly: '自製',
  Manufactured: '組合',
  Outsourced: '委外',
  Purchased: '採購',
  Virtual: '虛擬'
};

const nf = new Intl.NumberFormat('zh-TW', { maximumFractionDigits: 2 });
const money = v => (v === 0 ? '—' : nf.format(Math.round(v * 100) / 100));
const qty = v => nf.format(Math.round(v * 1000) / 1000);
const pct = v => (v === 0 ? '—' : `${(v * 100).toFixed(1)}%`);

const el = (tag, cls, text) => {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  if (text !== undefined) node.textContent = text;
  return node;
};

export function renderTotals(target, result) {
  const rows = [
    ['材料（未稅）', result.materialCostExcludingTax],
    ['人工', result.totalLabCost],
    ['製造', result.totalManufacturingCost],
    ['委外', result.totalOutsourcingCost]
  ];

  target.replaceChildren(
    ...rows.map(([label, value]) => {
      const box = el('div', 'total');
      box.append(el('span', 'total-label', label), el('strong', 'total-value', money(value)));
      return box;
    }),
    (() => {
      const box = el('div', 'total grand');
      box.append(
        el('span', 'total-label', `合計（未稅 · ${result.baseCurrency}）`),
        el('strong', 'total-value', money(result.grandTotalExcludingTax)),
        el('span', 'total-sub', `含稅 ${money(result.grandTotalIncludingTax)}`)
      );
      return box;
    })()
  );
}

export function renderWarnings(target, warnings) {
  target.replaceChildren(...warnings.map(w => el('li', null, w)));
}

export function renderBom(target, lines) {
  target.replaceChildren(...lines.map(line => {
    const tr = el('tr', line.skippedByGroup || line.isCircular ? 'muted' : '');

    const code = el('td', 'code');
    // 用縮排呈現階層，比在料號前面塞符號好讀。
    code.style.paddingLeft = `${8 + line.level * 14}px`;
    code.textContent = line.code;
    tr.append(code);

    const part = el('td', 'mono');
    part.append(document.createTextNode(line.partCode));
    if (line.isCircular) part.append(el('span', 'flag red', '循環參照'));
    if (line.skippedByGroup) part.append(el('span', 'flag grey', '替代料略過'));
    tr.append(part);

    tr.append(el('td', null, line.description));
    tr.append(el('td', 'num', qty(line.quantity)));
    tr.append(el('td', 'num', pct(line.lossRate)));
    tr.append(el('td', 'mono', line.currency || '—'));
    tr.append(el('td', 'num', money(line.unitPrice)));
    tr.append(el('td', 'num', money(line.localUnitPrice)));
    tr.append(el('td', 'num', pct(line.taxRate)));
    tr.append(el('td', 'num', money(line.materialCost)));
    tr.append(el('td', 'num', money(line.labCost)));
    tr.append(el('td', 'num', money(line.manufacturingCost)));
    tr.append(el('td', 'num', money(line.outsourcingCost)));

    const src = el('td', 'src');
    src.append(el('span', 'flag', RESOURCE_LABEL[line.resource] ?? line.resource));
    if (line.quoteFound) src.append(el('span', 'flag green', '報價'));
    if (line.supplierName) src.append(document.createTextNode(' ' + line.supplierName));
    tr.append(src);

    return tr;
  }));
}

export function toCsv(result) {
  const head = ['階層', '料號', '品名', '規格', '單位', '取得方式', '用量', '損耗率',
    '幣別', '單價', '匯率', '本位幣單價', '稅率', '材料', '人工', '製造', '委外', '廠商', '備註'];

  const rows = result.lines.map(l => [
    l.code, l.partCode, l.description, l.spec, l.unit,
    RESOURCE_LABEL[l.resource] ?? l.resource,
    l.quantity, l.lossRate, l.currency, l.unitPrice, l.exchangeRate,
    l.localUnitPrice, l.taxRate, l.materialCost, l.labCost,
    l.manufacturingCost, l.outsourcingCost, l.supplierName,
    l.isCircular ? '循環參照' : l.skippedByGroup ? '替代料略過' : ''
  ]);

  const esc = v => {
    const s = String(v ?? '');
    return /[",\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  };

  // 前置 BOM，Excel 開啟才不會把中文變成亂碼。
  return '﻿' + [head, ...rows].map(r => r.map(esc).join(',')).join('\r\n');
}
