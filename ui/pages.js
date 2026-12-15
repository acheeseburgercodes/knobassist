// Knob and General pages, sheets, and host messages.

// ---------- knob page ----------
function renderKnob() {
  K.triggers.forEach((t, i) => { $(`key-${i}`).textContent = t; });
  const d = K.device || {};
  $('device-name').textContent = d.key ? (d.name || 'Keyboard') : 'No keyboard detected yet';
  $('device-key').textContent = d.key ? d.key.replace('&', ' · ') : 'Turn the knob once to detect it.';
  const inputs = K.config.inputs || (K.config.inputs = { cable: true, dongle: true, bluetooth: true, other: true });
  const connected = new Set(d.connected || []);
  for (const [id, link] of [['cable', 'Cable'], ['dongle', 'Dongle'], ['bluetooth', 'Bluetooth']]) {
    $(`in-${id}`).checked = inputs[id] !== false;
    const last = d.last === link ? ' · last knob turn came from here' : '';
    $(`in-${id}-sub`).textContent = (connected.has(link) ? 'Connected now' : 'Not connected') + last;
  }
  $('in-other').checked = inputs.other !== false;
}
for (const sw of document.querySelectorAll('[data-input]')) {
  sw.addEventListener('change', () => {
    K.config.inputs[sw.dataset.input] = sw.checked;
    saveNow();
  });
}
$('reset-keys').addEventListener('click', () => send({ type: 'resetTriggers' }));

// ---------- appearance ----------
const darkQuery = matchMedia('(prefers-color-scheme: dark)');

function setAppearance(value) {
  if (!reduceMotion.matches) {
    document.documentElement.classList.add('theme-changing');
    setTimeout(() => document.documentElement.classList.remove('theme-changing'), 340);
  }
  K.config.appearance = value;
  send({ type: 'appearance', value });
  syncAppearance();
}

function syncAppearance() {
  const value = (K.config && K.config.appearance) || 'System';
  const seg = $('appearance');
  const buttons = [...seg.querySelectorAll('button')];
  buttons.forEach((b) => {
    const on = b.dataset.value === value;
    b.setAttribute('aria-checked', String(on));
    b.tabIndex = on ? 0 : -1;
  });
  const sel = buttons.find((b) => b.dataset.value === value);
  const thumb = seg.querySelector('.seg-thumb');
  if (sel && sel.offsetWidth) {
    thumb.style.width = `${sel.offsetWidth}px`;
    thumb.style.transform = `translateX(${sel.offsetLeft - 2}px)`;
  }
  const dark = darkQuery.matches;
  const t = $('theme-toggle');
  const label = dark ? 'Switch to light appearance' : 'Switch to dark appearance';
  t.setAttribute('aria-label', label);
  t.title = label;
}

$('theme-toggle').addEventListener('click', () => setAppearance(darkQuery.matches ? 'Light' : 'Dark'));
$('appearance').addEventListener('click', (e) => {
  const b = e.target.closest('button[data-value]');
  if (b) setAppearance(b.dataset.value);
});
$('appearance').addEventListener('keydown', (e) => {
  const order = ['System', 'Light', 'Dark'];
  const i = order.indexOf((K.config && K.config.appearance) || 'System');
  const d = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0;
  if (!d) return;
  e.preventDefault();
  const next = order[(i + d + 3) % 3];
  setAppearance(next);
  $('appearance').querySelector(`[data-value="${next}"]`).focus();
});
darkQuery.addEventListener('change', syncAppearance);

// ---------- general page ----------
function renderGeneral() {
  syncAppearance();
  $('opt-enabled').checked = !K.config.paused;
  $('opt-hud').checked = K.config.showOsd;
  $('opt-login').checked = !!K.autostart;
  $('settings-path').textContent = K.settingsPath || '';
}
$('opt-enabled').addEventListener('change', (e) => { K.config.paused = !e.target.checked; save(); renderSidebar(); });
$('opt-hud').addEventListener('change', (e) => { K.config.showOsd = e.target.checked; save(); });
$('opt-login').addEventListener('change', (e) => send({ type: 'autostart', on: e.target.checked }));

// ---------- sheets ----------
let sheetReturn = null;
function openSheet(id, focusId) {
  sheetReturn = document.activeElement;
  $(id).hidden = false;
  $(focusId).focus();
}
function closeSheet(id) {
  $(id).hidden = true;
  if (sheetReturn && sheetReturn.isConnected && sheetReturn.focus) sheetReturn.focus();
}
document.addEventListener('keydown', (e) => {
  const open = [...document.querySelectorAll('.scrim')].find((s) => !s.hidden);
  if (!open) return;
  if (e.key === 'Escape') { e.preventDefault(); open.id === 'learn-sheet' ? cancelLearn() : closeSheet(open.id); return; }
  if (e.key !== 'Tab') return;
  const items = [...open.querySelectorAll('button:not([disabled])')];
  const i = items.indexOf(document.activeElement);
  e.preventDefault();
  items[(i + (e.shiftKey ? items.length - 1 : 1)) % items.length].focus();
});

let confirmAction = null;
function confirmSheet(title, text, onOk) {
  $('confirm-title').textContent = title;
  $('confirm-text').textContent = text;
  confirmAction = onOk;
  openSheet('confirm-sheet', 'confirm-cancel');
}
$('confirm-cancel').addEventListener('click', () => closeSheet('confirm-sheet'));
$('confirm-ok').addEventListener('click', () => {
  $('confirm-sheet').hidden = true;
  const fn = confirmAction; confirmAction = null;
  if (fn) fn();
});

$('delete-mode').addEventListener('click', () => {
  confirmSheet(`Delete “${curMode().name}”?`, 'Its actions will be removed. You can’t undo this.', () => {
    const i = K.page.index;
    if (K.config.modes.length <= 1) return;
    K.config.modes.splice(i, 1);
    if (K.config.activeMode > i || K.config.activeMode >= K.config.modes.length)
      K.config.activeMode = Math.max(0, K.config.activeMode - 1);
    saveNow();
    go({ kind: 'mode', index: Math.max(0, i - 1) });
    $('mode-title').focus();
  });
});

const LEARN_TEXT = ['Turn the knob right once.', 'Now turn it left once.', 'Now press the knob.'];
function setLearnStep(step) {
  [...$('learn-steps').children].forEach((li, i) => { li.className = i < step ? 'done' : i === step ? 'now' : ''; });
  $('learn-text').textContent = step > 2 ? 'Done. The knob keys are saved.' : LEARN_TEXT[step];
}
function cancelLearn() { send({ type: 'cancelLearn' }); }
$('learn').addEventListener('click', () => { setLearnStep(0); openSheet('learn-sheet', 'learn-cancel'); send({ type: 'learn' }); });
$('learn-cancel').addEventListener('click', () => {
  if ($('learn-cancel').textContent === 'Done') closeSheet('learn-sheet'); else cancelLearn();
});

// ---------- host messages ----------
function applyConfig(msg) {
  K.config = msg.config;
  K.config.macros = K.config.macros || [];
  const l = K.config.lighting = K.config.lighting || {};
  l.mode = l.mode || 'Keep';
  l.keys = l.keys || {};
  l.sound = l.sound || { source: 'System', style: 'Spectrum', color: 'rainbow', sensitivity: 6, base: 8 };
  l.starry = l.starry || { color: '#64d2ff', density: 3, speed: 3, base: 0 };
  l.modeColor = l.modeColor || 'Off';
  l.indicatorKeys = l.indicatorKeys || [43, 31];
  l.numberKey = l.numberKey || { enabled: false, effect: 'Solid', brightness: 5, flashOverBuiltIn: false };
  if (msg.device !== undefined) K.device = msg.device;
  if (msg.triggers) K.triggers = msg.triggers;
}

function rerender() {
  if (K.page.kind === 'mode') renderMode();
  else if (K.page.kind === 'macro') { if (K.config.macros.length) renderMacro(); else return go({ kind: 'mode', index: K.config.activeMode }, { instant: true }); }
  else if (K.page.kind === 'knob') renderKnob();
  else if (K.page.kind === 'lights') renderLights();
  else renderGeneral();
  renderSidebar();
}

host && host.addEventListener('message', (e) => {
  const msg = e.data;
  switch (msg.type) {
    case 'init': {
      K.actions = msg.actions;
      K.byId = Object.fromEntries(msg.actions.map((a) => [a.id, a]));
      K.autostart = msg.autostart;
      K.settingsPath = msg.settingsPath;
      L.layout = msg.layout;
      applyConfig(msg);
      const h = decodeURIComponent(location.hash.slice(1));
      go(h === 'knob' || h === 'general' || h === 'lights' ? { kind: h } : h === 'lights-bottom' ? { kind: 'lights' } : h === 'knob-bottom' ? { kind: 'knob' } : h === 'macro' && K.config.macros.length ? { kind: 'macro', index: 0 } : { kind: 'mode', index: K.config.activeMode }, { instant: true });
      if (h === 'mode-bottom' || h === 'lights-bottom' || h === 'knob-bottom') $('content').scrollTop = 1e5; // used by the screenshot check
      syncAppearance();
      K.ready = true;
      break;
    }
    case 'config': {
      // An outside change (knob press cycled modes, tray menu). Don't clobber typing.
      clearTimeout(K.saveTimer);
      const prevActive = K.config.activeMode;
      applyConfig(msg);
      // If you were looking at the active mode and the knob switched it, slide to the new one.
      if (K.page.kind === 'mode' && K.page.index === prevActive && K.config.activeMode !== prevActive) {
        go({ kind: 'mode', index: K.config.activeMode });
      } else rerender();
      break;
    }
    case 'device':
      K.device = msg.device;
      if (K.page.kind === 'knob') renderKnob();
      break;
    case 'knob': {
      if (msg.deviceInfo) K.device = msg.deviceInfo;
      if (msg.ignored && K.page.kind === 'knob') renderKnob();
      if (msg.ignored) break;
      const slotName = ['Turn right', 'Turn left', 'Press'][msg.slot];
      if (K.page.kind === 'mode') {
        window.Dial.show(msg.slot, `${slotName} → ${msg.action}`, msg.mode);
        // Mirror the real knob in the preview window too (it already acted for real).
        const mode = K.config.modes[msg.modeIndex];
        const action = mode && mode[SLOTS[msg.slot].key];
        if (action) window.Pane.show(action, { triggerKey: K.triggers[msg.slot], macro: action.type === 'Macro' ? macroById(action.text) : null });
      }
      if (K.page.kind === 'knob') renderKnob();
      break;
    }
    case 'learn':
      if (msg.cancelled) { closeSheet('learn-sheet'); $('learn-cancel').textContent = 'Cancel'; break; }
      setLearnStep(msg.step);
      $('learn-cancel').textContent = msg.step > 2 ? 'Done' : 'Cancel';
      break;
    case 'level': if (msg.kind === 'brightness') { window.Pane.level('brightness', msg.value); window.Dial.kick(); } break;
    case 'lightsStatus': onLightsStatus(msg); break;
    case 'sound': onSound(msg); break;
    case 'recorded': Recorder.recorded(msg); break;
    case 'recordEnd': Recorder.ended(msg); break;
    case 'macro': onMacroState(msg); break;
    case 'autostart':
      K.autostart = msg.on;
      if (K.page.kind === 'general') renderGeneral();
      break;
  }
});

send({ type: 'ready' });
