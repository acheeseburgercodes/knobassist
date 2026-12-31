// KnobAssist settings page. The host (C#) owns the engine; this page edits a copy of
// the config and sends it back. Messages: see MainForm.cs.
const $ = (id) => document.getElementById(id);
const host = window.chrome && window.chrome.webview;
const send = (msg) => host && host.postMessage(msg);
const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');

const K = {
  config: null, actions: [], byId: {}, triggers: ['', '', ''], device: null,
  page: { kind: 'mode', index: 0 }, saveTimer: 0,
};
const SLOTS = [
  { key: 'turnRight', name: 'Turn right' },
  { key: 'turnLeft', name: 'Turn left' },
  { key: 'press', name: 'Press' },
];
const GROUP_ORDER = ['General', 'Sound', 'Scroll & Zoom', 'Display', 'Media', 'Custom', 'Modes'];

const ICONS = {
  Sound: '<path d="M2.5 6.2h2.2L8 3.5v9L4.7 9.8H2.5z"/><path d="M10.5 5.8a3 3 0 010 4.4M12.3 4a5.5 5.5 0 010 8"/>',
  'Scroll & Zoom': '<path d="M8 2.5v11M5 5.5l3-3 3 3M5 10.5l3 3 3-3"/>',
  Display: '<circle cx="8" cy="8" r="2.6"/><path d="M8 1.8v1.4M8 12.8v1.4M1.8 8h1.4M12.8 8h1.4M3.6 3.6l1 1M11.4 11.4l1 1M3.6 12.4l1-1M11.4 4.6l1-1"/>',
  Media: '<path d="M5 3.5v9l7.5-4.5z"/>',
  Custom: '<rect x="2" y="4" width="12" height="8" rx="1.6"/><path d="M5 10h6M4.8 7h.4M7.8 7h.4M10.8 7h.4"/>',
  Modes: '<path d="M3 5.5h8.5L9 3M13 10.5H4.5L7 13"/>',
  General: '<circle cx="8" cy="8" r="5.5"/><path d="M8 8l2.8-2.8"/>',
  Macro: '<path d="M3 4.5h6M3 8h10M3 11.5h7"/><path d="M11.5 3l1.5 1.5L11.5 6"/>',
};
const CHECK = '<svg class="side-check" viewBox="0 0 16 16" aria-hidden="true"><path d="M3.5 8.5l3 3 6-7"/></svg>';

// ---------- formatting ----------
function amountText(type, n) {
  switch (type) {
    case 'VolumeUp': case 'VolumeDown': return `${n * 2}%`;
    case 'BrightnessUp': case 'BrightnessDown': return `${n}%`;
    case 'ScrollUp': case 'ScrollDown': case 'ScrollLeft': case 'ScrollRight': return n === 1 ? '1 notch' : `${n} notches`;
    case 'ZoomIn': case 'ZoomOut': return n === 1 ? '1 step' : `${n} steps`;
    case 'KeyCombo': case 'Macro': return n === 1 ? 'once' : `${n} times`;
    default: return '';
  }
}
const hasAmount = (type) => !!(K.byId[type] && K.byId[type].repeats);
const macroById = (id) => (K.config.macros || []).find((m) => m.id === id);
function describe(action) {
  const a = K.byId[action.type];
  let s = a ? a.label.replace(/…$/, '') : action.type;
  if (action.type === 'Macro') { const m = macroById(action.text); s = `Macro ${m ? m.name : '(none)'}`; }
  else if (action.type === 'KeyCombo') s = action.text ? `Send ${prettyCombo(action.text)}` : 'Send keys';
  else if (action.type === 'RunCommand') { if (action.text) s += ' ' + action.text; }
  if (hasAmount(action.type) && action.amount > 1 && action.type !== 'RunCommand') s += ' ' + amountText(action.type, action.amount);
  return s;
}

// ---------- persistence ----------
function save() {
  clearTimeout(K.saveTimer);
  K.saveTimer = setTimeout(() => send({ type: 'save', config: K.config }), 220);
}
function saveNow() {
  clearTimeout(K.saveTimer);
  send({ type: 'save', config: K.config });
}

// ---------- sidebar ----------
function modeGroup(mode) { const a = K.byId[mode.turnRight.type]; return a ? a.group : 'General'; }

function sideItem(title, sub, icon, selected, extra, onClick) {
  const li = document.createElement('li');
  const b = document.createElement('button');
  b.type = 'button'; b.className = 'side-item'; b.setAttribute('role', 'option');
  b.setAttribute('aria-selected', String(selected));
  b.innerHTML = `<span class="glyph"><svg viewBox="0 0 16 16" aria-hidden="true">${icon}</svg></span>
    <span class="side-text"><span class="side-title"></span><span class="side-sub"></span></span>${extra || ''}`;
  b.querySelector('.side-title').textContent = title;
  b.querySelector('.side-sub').textContent = sub;
  b.addEventListener('click', onClick);
  li.append(b);
  return { li, b };
}

function renderSidebar() {
  const list = $('mode-list');
  list.replaceChildren();
  K.config.modes.forEach((m, i) => {
    const active = i === K.config.activeMode;
    const sub = m.apps && m.apps.trim() ? `Auto · ${m.apps.trim()}` : `${describe(m.turnRight)} / ${describe(m.turnLeft)}`;
    const { li, b } = sideItem(m.name || 'Untitled', sub, ICONS[modeGroup(m)] || ICONS.General,
      K.page.kind === 'mode' && K.page.index === i, active ? CHECK : '', () => go({ kind: 'mode', index: i }));
    b.setAttribute('aria-label', `${m.name}${active ? ', active' : ''}. ${sub}`);
    list.append(li);
  });
  const ml = $('macro-list');
  ml.replaceChildren();
  (K.config.macros || []).forEach((m, i) => {
    const n = m.steps.length;
    const { li } = sideItem(m.name || 'Untitled', n === 1 ? '1 step' : `${n} steps`, ICONS.Macro,
      K.page.kind === 'macro' && K.page.index === i, '', () => go({ kind: 'macro', index: i }));
    ml.append(li);
  });
  for (const b of document.querySelectorAll('.side-item[data-page]'))
    b.setAttribute('aria-selected', String(K.page.kind === b.dataset.page));
  $('status').classList.toggle('off', K.config.paused);
  const cur = K.config.modes[K.config.activeMode];
  $('status-text').textContent = K.config.paused ? 'Off' : `On · ${cur ? cur.name : ''}`;
  placeHighlight();
}

let highlightPlaced = false;
function placeHighlight() {
  const hl = $('side-highlight');
  const sel = document.querySelector('.sidebar .side-item[aria-selected="true"]');
  if (!sel) { hl.style.opacity = '0'; return; }
  const sb = $('sidebar').getBoundingClientRect();
  const r = sel.getBoundingClientRect();
  const y = r.top - sb.top + $('sidebar').scrollTop;
  hl.classList.toggle('instant', !highlightPlaced || reduceMotion.matches);
  hl.style.transform = `translateY(${y}px)`;
  hl.style.height = `${r.height}px`;
  hl.style.opacity = '1';
  highlightPlaced = true;
}
addEventListener('resize', () => { highlightPlaced = false; placeHighlight(); });

// ---------- navigation with a sliding transition ----------
function pageOrder(p) {
  if (p.kind === 'mode') return p.index;
  if (p.kind === 'macro') return 1000 + p.index;
  return { knob: 2000, lights: 2001 }[p.kind] ?? 2002;
}
const pageEl = (p) => $(p.kind === 'mode' ? 'page-mode' : p.kind === 'macro' ? 'page-macro' : `page-${p.kind}`);

function snapshotLeaving(el) {
  const clone = el.cloneNode(true);
  // cloneNode keeps attributes, not live values; copy what's on screen.
  const src = el.querySelectorAll('input, select'), dst = clone.querySelectorAll('input, select');
  src.forEach((s, i) => { if (s.type === 'checkbox') dst[i].checked = s.checked; else dst[i].value = s.value; });
  clone.removeAttribute('id');
  clone.querySelectorAll('[id]').forEach((n) => n.removeAttribute('id'));
  clone.classList.add('page-leaving');
  clone.setAttribute('aria-hidden', 'true');
  clone.inert = true;
  return clone;
}

function go(page, opts = {}) {
  const from = K.page;
  const same = from.kind === page.kind && from.index === page.index;
  const animate = !opts.instant && !same && !reduceMotion.matches && K.ready;
  const dir = Math.sign(pageOrder(page) - pageOrder(from)) || 1;
  const content = $('content');

  let leaving = null;
  if (animate) {
    const old = pageEl(from);
    leaving = snapshotLeaving(old);
    leaving.style.top = `${-content.scrollTop}px`;
    $('pages').append(leaving);
  }

  K.page = page;
  for (const id of ['page-mode', 'page-macro', 'page-knob', 'page-lights', 'page-general']) $(id).hidden = true;
  pageEl(page).hidden = false;
  if (page.kind !== 'lights' && window.setMeter) setMeter(false);
  if (!same && page.kind === 'mode') window.Dial.reset();
  if (page.kind === 'mode') renderMode();
  else if (page.kind === 'macro') renderMacro();
  else if (page.kind === 'knob') { renderKnob(); send({ type: 'refreshDevice' }); }
  else if (page.kind === 'lights') renderLights();
  else renderGeneral();
  renderSidebar();
  if (!same) content.scrollTop = 0;

  if (animate) {
    const easing = 'cubic-bezier(0.22, 0.9, 0.24, 1)';
    leaving.animate([{ transform: 'none', opacity: 1 }, { transform: `translateY(${-dir * 28}px)`, opacity: 0 }],
      { duration: 200, easing: 'cubic-bezier(0.4, 0, 1, 1)', fill: 'forwards' }).finished.then(() => leaving.remove());
    pageEl(page).animate([{ transform: `translateY(${dir * 36}px)`, opacity: 0 }, { transform: 'none', opacity: 1 }],
      { duration: 340, delay: 40, easing, fill: 'backwards' });
  }
}

// ---------- mode page ----------
const curMode = () => K.config.modes[K.page.index];

function renderMode() {
  K.page.index = Math.min(K.page.index, K.config.modes.length - 1);
  const m = curMode();
  const title = $('mode-title');
  if (document.activeElement !== title) title.value = m.name;
  const active = K.page.index === K.config.activeMode;
  $('active-badge').hidden = !active;
  $('use-mode').hidden = active;
  $('delete-mode').disabled = K.config.modes.length <= 1;
  const apps = $('mode-apps');
  if (document.activeElement !== apps) apps.value = m.apps || '';
  window.Dial.setMode(m.name);
  renderSlots();
  renderModeKeyColor();
}

function renderModeKeyColor() {
  const m = curMode(), i = K.page.index;
  const cur = modeColorOf(i);
  swatches('mode-swatches', PAINT.slice(0, 8).map((h) => [h, h]), cur, (hex) => { m.color = hex; save(); renderModeKeyColor(); }, 'Mode key colour');
  const inp = $('mode-color');
  inp.value = cur;
  inp.oninput = () => { m.color = inp.value; save(); };
  inp.onchange = () => renderModeKeyColor();
  const l = K.config.lighting;
  const where = l.modeColor === 'Keys' ? `on ${l.indicatorKeys.map(labelOf).join(' and ') || 'the indicator keys'}` : 'on the whole keyboard';
  $('mode-color-note').textContent = l.modeColor === 'Off'
    ? 'To show this colour on the keyboard, turn on Knob mode colour in Lights & Sound.'
    : `Shown ${where} while this mode is in use.`;
}

function actionSelect(slotIndex, value) {
  const sel = document.createElement('select');
  sel.className = 'select';
  sel.id = `slot-${slotIndex}`;
  for (const g of GROUP_ORDER) {
    const items = K.actions.filter((a) => a.group === g);
    if (!items.length) continue;
    const og = document.createElement('optgroup');
    og.label = g;
    for (const a of items) og.append(new Option(a.label, a.id, false, a.id === value));
    sel.append(og);
  }
  return sel;
}

function stepper(label, value, fmt, min, max, step, onChange) {
  const wrap = document.createElement('div');
  wrap.className = 'stepper';
  wrap.setAttribute('role', 'group');
  wrap.setAttribute('aria-label', label);
  wrap.innerHTML = `<button type="button" aria-label="Less"><svg viewBox="0 0 16 16"><path d="M3.5 8h9"/></svg></button>
    <output aria-live="polite"></output>
    <button type="button" aria-label="More"><svg viewBox="0 0 16 16"><path d="M8 3.5v9M3.5 8h9"/></svg></button>`;
  const out = wrap.querySelector('output');
  const [less, more] = wrap.querySelectorAll('button');
  let v = value;
  const sync = () => { out.textContent = fmt(v); less.disabled = v <= min; more.disabled = v >= max; };
  const bump = (d) => { v = Math.min(max, Math.max(min, v + d)); sync(); onChange(v); };
  less.addEventListener('click', () => bump(-step));
  more.addEventListener('click', () => bump(step));
  sync();
  return wrap;
}

function slotExtra(i, s, action) {
  const meta = K.byId[action.type];
  const extra = document.createElement('div');
  extra.className = 'slot-extra';
  if (action.type === 'KeyCombo') {
    extra.append(Recorder.chip(action.text, `${s.name}: shortcut to send`, (combo) => {
      action.text = combo; saveNow(); renderSidebar(); renderSlots();
    }));
    return extra;
  }
  if (action.type === 'Macro') {
    const macros = K.config.macros || [];
    const row = document.createElement('div');
    row.className = 'recorder-row';
    if (!macros.length) {
      const b = document.createElement('button');
      b.className = 'btn'; b.type = 'button'; b.textContent = 'Create a Macro';
      b.addEventListener('click', () => { const idx = addMacro(); action.text = K.config.macros[idx].id; saveNow(); go({ kind: 'macro', index: idx }); });
      row.append(b);
    } else {
      const sel = document.createElement('select');
      sel.className = 'select';
      sel.setAttribute('aria-label', `${s.name}: macro to run`);
      if (!macroById(action.text)) { action.text = macros[0].id; save(); }
      for (const m of macros) sel.append(new Option(m.name, m.id, false, m.id === action.text));
      sel.addEventListener('change', () => { action.text = sel.value; save(); renderSidebar(); });
      const edit = document.createElement('button');
      edit.className = 'btn plain'; edit.type = 'button'; edit.textContent = 'Edit Macro';
      edit.addEventListener('click', () => go({ kind: 'macro', index: macros.findIndex((m) => m.id === action.text) }));
      row.append(sel, edit);
    }
    extra.append(row);
    return extra;
  }
  if (meta && meta.hint) {
    const f = document.createElement('input');
    f.className = 'field full'; f.value = action.text || ''; f.placeholder = meta.hint; f.spellcheck = false;
    f.setAttribute('aria-label', `${s.name}: command to run`);
    f.addEventListener('input', () => { action.text = f.value; save(); renderSidebar(); });
    extra.append(f);
    return extra;
  }
  return null;
}

function renderSlots() {
  const group = $('slot-group');
  group.replaceChildren();
  const m = curMode();
  SLOTS.forEach((s, i) => {
    const action = m[s.key];
    const row = document.createElement('div');
    row.className = 'row slot';
    const label = document.createElement('label');
    label.className = 'row-label'; label.htmlFor = `slot-${i}`; label.textContent = s.name;
    const controls = document.createElement('div');
    controls.className = 'slot-controls';
    const sel = actionSelect(i, action.type);
    sel.addEventListener('change', () => {
      const a = K.byId[sel.value];
      action.type = sel.value;
      action.amount = a ? a.amount : 1;
      if (sel.value !== 'RunCommand') action.text = sel.value === 'KeyCombo' || sel.value === 'Macro' ? '' : action.text;
      save(); renderSlots(); renderSidebar();
      $(`slot-${i}`).focus();
    });
    controls.append(sel);
    if (hasAmount(action.type))
      controls.append(stepper(`${s.name} amount`, action.amount, (v) => amountText(action.type, v), 1, 50, 1,
        (v) => { action.amount = v; save(); renderSidebar(); }));
    row.append(label, controls);
    const extra = slotExtra(i, s, action);
    if (extra) row.append(extra);
    group.append(row);
  });
}

// Called by dial.js: show the step and run this mode's action for real.
// System-level actions run for real from the preview; everything that would send input
// (and so land in this window) is only shown in the preview window. Mirrors Engine.RunsInPreview.
const RUNS_FOR_REAL = new Set(['VolumeUp', 'VolumeDown', 'Mute', 'BrightnessUp', 'BrightnessDown', 'NextMode', 'PrevMode']);

window.KnobApp = {
  turn(slot, rotate) {
    if (K.page.kind !== 'mode') return;
    const m = curMode();
    const action = m[SLOTS[slot].key];
    const real = RUNS_FOR_REAL.has(action.type);
    const note = real || action.type === 'None' ? '' : ' · preview';
    window.Dial.show(slot, `${SLOTS[slot].name} → ${describe(action)}${note}`, m.name, rotate);
    window.Pane.show(action, { triggerKey: K.triggers[slot], macro: action.type === 'Macro' ? macroById(action.text) : null });
    window.Dial.kick();
    if (real) {
      saveNow(); // make sure the host runs what is on screen
      send({ type: 'perform', mode: K.page.index, slot });
    }
  },
};

$('mode-title').addEventListener('input', (e) => { curMode().name = e.target.value; save(); renderSidebar(); window.Dial.setMode(e.target.value); });
$('mode-title').addEventListener('blur', (e) => { if (!e.target.value.trim()) { curMode().name = 'Untitled'; e.target.value = 'Untitled'; save(); renderSidebar(); } });
$('mode-apps').addEventListener('input', (e) => { curMode().apps = e.target.value; save(); renderSidebar(); });
$('use-mode').addEventListener('click', () => { K.config.activeMode = K.page.index; save(); renderMode(); renderSidebar(); $('mode-title').focus(); });
$('add-mode').addEventListener('click', () => {
  K.config.modes.push({
    name: `Mode ${K.config.modes.length + 1}`, apps: '',
    turnRight: { type: 'ScrollDown', amount: 1, text: '' },
    turnLeft: { type: 'ScrollUp', amount: 1, text: '' },
    press: { type: 'NextMode', amount: 1, text: '' },
  });
  save();
  go({ kind: 'mode', index: K.config.modes.length - 1 });
  $('mode-title').focus(); $('mode-title').select();
});
for (const b of document.querySelectorAll('.side-item[data-page]')) b.addEventListener('click', () => go({ kind: b.dataset.page }));
