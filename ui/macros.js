// Macro editor: a named list of steps (shortcut, text, wait, command).
const STEP_LABEL = { Keys: 'Shortcut', Text: 'Type text', Delay: 'Wait', Command: 'Command' };
const curMacro = () => K.config.macros[K.page.index];
let recording = false, freshStep = -1;

function addMacro() {
  K.config.macros = K.config.macros || [];
  const id = Math.random().toString(16).slice(2, 10);
  K.config.macros.push({ id, name: `Macro ${K.config.macros.length + 1}`, steps: [] });
  save();
  return K.config.macros.length - 1;
}

function newStep(kind) {
  return { kind, value: '', ms: kind === 'Delay' ? 200 : 100 };
}

function stepRow(step, i, total) {
  const row = document.createElement('div');
  row.className = 'step' + (i === freshStep ? ' new' : '');
  row.setAttribute('role', 'listitem');
  const num = document.createElement('span');
  num.className = 'step-num'; num.textContent = i + 1; num.setAttribute('aria-hidden', 'true');
  const kind = document.createElement('span');
  kind.className = 'step-kind'; kind.textContent = STEP_LABEL[step.kind];
  const body = document.createElement('div');
  body.className = 'step-body';
  const label = `Step ${i + 1}, ${STEP_LABEL[step.kind]}`;

  if (step.kind === 'Keys') {
    body.append(Recorder.chip(step.value, label, (c) => { step.value = c; saveNow(); renderMacro(); }));
  } else if (step.kind === 'Delay') {
    body.append(stepper(`${label} length`, step.ms, (v) => (v >= 1000 ? `${(v / 1000).toFixed(v % 1000 ? 2 : 0)} s` : `${v} ms`),
      50, 10000, step.ms >= 1000 ? 250 : 50, (v) => { step.ms = v; save(); }));
  } else {
    const f = document.createElement('input');
    f.className = 'field'; f.value = step.value; f.spellcheck = false;
    f.placeholder = step.kind === 'Text' ? 'Text to type' : 'e.g. start "" notepad.exe';
    f.setAttribute('aria-label', label);
    f.addEventListener('input', () => { step.value = f.value; save(); });
    body.append(f);
  }

  const tools = document.createElement('div');
  tools.className = 'step-tools';
  const tool = (svg, name, disabled, fn, cls = '') => {
    const b = document.createElement('button');
    b.type = 'button'; b.className = 'icon-btn ' + cls; b.disabled = disabled;
    b.setAttribute('aria-label', `${name} step ${i + 1}`); b.title = name;
    b.innerHTML = `<svg viewBox="0 0 16 16" aria-hidden="true">${svg}</svg>`;
    b.addEventListener('click', fn);
    tools.append(b);
  };
  const steps = curMacro().steps;
  tool('<path d="M8 12.5v-9M4.5 7L8 3.5 11.5 7"/>', 'Move up', i === 0, () => { [steps[i - 1], steps[i]] = [steps[i], steps[i - 1]]; save(); renderMacro(); });
  tool('<path d="M8 3.5v9M4.5 9L8 12.5 11.5 9"/>', 'Move down', i === total - 1, () => { [steps[i + 1], steps[i]] = [steps[i], steps[i + 1]]; save(); renderMacro(); });
  tool('<path d="M3.5 4.5h9M6.5 4.5V3h3v1.5M5 4.5l.6 8.5h4.8l.6-8.5"/>', 'Delete', false, () => { steps.splice(i, 1); save(); renderMacro(); renderSidebar(); }, 'danger');

  row.append(num, kind, body, tools);
  return row;
}

function renderMacro() {
  K.page.index = Math.min(K.page.index, K.config.macros.length - 1);
  const m = curMacro();
  const title = $('macro-title');
  if (document.activeElement !== title) title.value = m.name;
  const list = $('step-list');
  list.replaceChildren(...m.steps.map((s, i) => stepRow(s, i, m.steps.length)));
  list.hidden = m.steps.length === 0;
  $('steps-empty').hidden = m.steps.length > 0;
  freshStep = -1;

  // Where it's used.
  const uses = [];
  K.config.modes.forEach((mode) => SLOTS.forEach((s) => {
    const a = mode[s.key];
    if (a.type === 'Macro' && a.text === m.id) uses.push(`${mode.name} → ${s.name}`);
  }));
  $('macro-usage').textContent = uses.length
    ? `Used by ${uses.join(', ')}.`
    : 'Not on the knob yet. In a mode, set an action to “Run macro…” and pick this macro.';
  syncRecordButton();
}

function syncRecordButton() {
  const b = $('macro-record');
  b.setAttribute('aria-pressed', String(recording));
  $('macro-record-label').textContent = recording ? 'Stop' : 'Record';
  $('rec-banner').hidden = !recording;
  $('macro-test').disabled = recording;
}

// Recording: each key becomes a step; pauses become waits; plain typing is merged into text.
$('macro-record').addEventListener('click', () => {
  if (recording) { Recorder.stop(); return; }
  const m = curMacro();
  let lastText = null;
  recording = true;
  syncRecordButton();
  Recorder.listenSequence((r) => {
    if (m.steps.length >= 300) return Recorder.stop();
    const gap = m.steps.length ? r.gap : 0;
    const mergeText = r.ch && lastText && gap < 1000;
    if (!mergeText && gap >= 120) m.steps.push({ kind: 'Delay', value: '', ms: Math.min(10000, Math.round(gap / 50) * 50) });
    if (r.ch) {
      if (mergeText) lastText.value += r.ch;
      else { lastText = { kind: 'Text', value: r.ch, ms: 100 }; m.steps.push(lastText); }
    } else {
      lastText = null;
      m.steps.push({ kind: 'Keys', value: r.combo, ms: 100 });
    }
    freshStep = m.steps.length - 1;
    save();
    renderMacro();
    renderSidebar();
  }, () => {
    recording = false;
    saveNow();
    renderMacro();
  });
});

let testTimer = 0;
$('macro-test').addEventListener('click', () => {
  const b = $('macro-test');
  if (testTimer) { clearInterval(testTimer); testTimer = 0; b.textContent = 'Test'; return; }
  saveNow();
  // Give the user time to switch to the window the macro should type into.
  let n = 3;
  b.textContent = `Starting in ${n}…`;
  testTimer = setInterval(() => {
    n -= 1;
    if (n > 0) { b.textContent = `Starting in ${n}…`; return; }
    clearInterval(testTimer); testTimer = 0;
    b.textContent = 'Running…';
    send({ type: 'runMacro', id: curMacro().id });
  }, 1000);
});

for (const b of document.querySelectorAll('[data-add]')) {
  b.addEventListener('click', () => {
    const m = curMacro();
    m.steps.push(newStep(b.dataset.add));
    freshStep = m.steps.length - 1;
    save();
    renderMacro();
    renderSidebar();
    const last = $('step-list').lastElementChild;
    const target = last && last.querySelector('input, .recorder, .stepper button:last-child');
    if (target) target.focus();
  });
}

$('macro-title').addEventListener('input', (e) => { curMacro().name = e.target.value; save(); renderSidebar(); });
$('macro-title').addEventListener('blur', (e) => { if (!e.target.value.trim()) { curMacro().name = 'Untitled'; e.target.value = 'Untitled'; save(); renderSidebar(); } });
$('add-macro').addEventListener('click', () => {
  const idx = addMacro();
  go({ kind: 'macro', index: idx });
  $('macro-title').focus(); $('macro-title').select();
});
$('delete-macro').addEventListener('click', () => {
  const m = curMacro();
  confirmSheet(`Delete “${m.name}”?`, 'Any knob actions that run it will do nothing until you pick another macro. You can’t undo this.', () => {
    const i = K.page.index;
    K.config.macros.splice(i, 1);
    saveNow();
    if (K.config.macros.length) go({ kind: 'macro', index: Math.max(0, i - 1) });
    else go({ kind: 'mode', index: K.config.activeMode });
  });
});

function onMacroState(msg) {
  if (!msg.running && K.page.kind === 'macro') $('macro-test').textContent = 'Test';
}
