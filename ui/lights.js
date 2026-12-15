// Lights & Sound page: keyboard map, built-in effects, one-colour starry dots, per-key painting,
// sound-reactive lights, and the knob mode colour (indicator keys or whole keyboard).
const STARRY1 = 'starry1';
const EFFECTS = [
  [1, 'Left and right ripples'], [2, 'Starry dots (rainbow / preset colours)'], [STARRY1, 'Starry dots · one colour'],
  [3, 'Up and down ripples'], [4, 'Bidirectional burst'], [5, 'Spectrum cycle'], [6, 'Kaleidoscope'],
  [7, 'Static colour'], [8, 'Breathing'], [9, 'Cross'], [11, 'Single-key breathing'], [12, 'Scrolling picture'],
  [15, 'Top and bottom'], [16, 'Rain'], [17, 'Windmill'], [18, 'Sine wave'], [19, 'Galloping'],
];
// The keyboard's built-in effect palette (index = colour code).
const FX_PALETTE = [['Red', '#ff0000'], ['Green', '#00ff00'], ['Blue', '#0000ff'], ['Yellow', '#ffff00'],
  ['Magenta', '#ff00ff'], ['Cyan', '#00ffff'], ['White', '#ffffff'], ['Rainbow', null]];
const PAINT = ['#ff3b30', '#ff9500', '#ffcc00', '#34c759', '#00c7be', '#0a84ff', '#5e5ce6', '#bf5af2', '#ff2d55', '#ffffff'];
// Mirrors LightingConfig.DefaultModeColors.
const MODE_DEFAULTS = ['#0a84ff', '#34c759', '#ff9f0a', '#bf5af2', '#ff375f', '#64d2ff', '#ffd60a', '#ac8e68'];

const L = { layout: null, keyEls: new Map(), paint: '#0a84ff', painting: false, erase: false, pickKeys: false,
  sound: { level: 0, bands: new Array(16).fill(0) }, meterOn: false, stars: new Map(), raf: 0, last: 0 };
const lightCfg = () => K.config.lighting;
const isLive = (m) => m === 'Sound' || m === 'Starry';

function modeColorOf(i) {
  const m = K.config.modes[i];
  return (m && m.color) || MODE_DEFAULTS[Math.max(0, i) % MODE_DEFAULTS.length];
}
const activeModeColor = () => modeColorOf(K.config.activeMode);
const labelOf = (led) => { const k = L.keyEls.get(led); return k ? k.key.label : `#${led}`; };

// ---------- shared small controls ----------
function segment(id, value, onPick) {
  const seg = $(id);
  const buttons = [...seg.querySelectorAll('button')];
  buttons.forEach((b) => {
    const on = b.dataset.value === String(value);
    b.setAttribute('aria-checked', String(on));
    b.tabIndex = on ? 0 : -1;
    b.onclick = () => onPick(b.dataset.value);
  });
  seg.onkeydown = (e) => {
    const d = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0;
    if (!d) return;
    e.preventDefault();
    const i = buttons.findIndex((b) => b.dataset.value === String(value));
    const next = buttons[(i + d + buttons.length) % buttons.length];
    onPick(next.dataset.value);
    requestAnimationFrame(() => seg.querySelector(`[data-value="${next.dataset.value}"]`).focus());
  };
  const sel = buttons.find((b) => b.dataset.value === String(value));
  const thumb = seg.querySelector('.seg-thumb');
  requestAnimationFrame(() => {
    if (sel && sel.offsetWidth) { thumb.style.width = `${sel.offsetWidth}px`; thumb.style.transform = `translateX(${sel.offsetLeft - 2}px)`; }
  });
}

function swatches(box, colors, selected, onPick, label, small) {
  if (typeof box === 'string') box = $(box);
  box.replaceChildren();
  colors.forEach(([name, hex]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'swatch' + (hex ? '' : ' rainbow') + (small ? ' small' : '');
    if (hex) b.style.background = hex;
    b.setAttribute('role', 'radio');
    b.setAttribute('aria-checked', String((selected || '').toLowerCase() === (hex || 'rainbow').toLowerCase()));
    b.setAttribute('aria-label', `${label}: ${name}`);
    b.title = name;
    b.addEventListener('click', () => onPick(hex || 'rainbow'));
    box.append(b);
  });
}

function mountStepper(id, label, value, fmt, min, max, step, onChange) {
  $(id).replaceChildren(stepper(label, value, fmt, min, max, step, onChange));
}

// ---------- keyboard map ----------
function buildKeyboard() {
  const kbd = $('kbd');
  kbd.replaceChildren();
  L.keyEls.clear();
  const { width, height, keys } = L.layout;
  const pad = 0.3;
  kbd.style.aspectRatio = `${width + pad * 2} / ${height + pad * 2 - 0.2}`;
  for (const k of keys) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'k';
    b.dataset.led = k.led;
    b.style.left = `${((k.x + pad + 0.04) / (width + pad * 2)) * 100}%`;
    b.style.top = `${((k.y + pad + 0.04) / (height + pad * 2 - 0.2)) * 100}%`;
    b.style.width = `${((k.w - 0.08) / (width + pad * 2)) * 100}%`;
    b.style.height = `${(0.92 / (height + pad * 2 - 0.2)) * 100}%`;
    b.setAttribute('aria-label', k.label);
    b.innerHTML = '<i class="glow"></i><span></span>';
    b.querySelector('span').textContent = k.label;
    kbd.append(b);
    L.keyEls.set(k.led, { el: b, glow: b.firstChild, key: k });
  }
  kbd.addEventListener('pointerdown', (e) => {
    const k = e.target.closest('.k');
    if (!k) return;
    if (L.pickKeys) { e.preventDefault(); toggleIndicator(Number(k.dataset.led)); return; }
    if (lightCfg().mode !== 'Custom') return;
    e.preventDefault();
    L.painting = true;
    L.erase = e.button === 2;
    kbd.setPointerCapture(e.pointerId);
    paintKey(k);
  });
  kbd.addEventListener('pointermove', (e) => {
    if (!L.painting) return;
    const el = document.elementFromPoint(e.clientX, e.clientY);
    const k = el && el.closest && el.closest('.k');
    if (k) paintKey(k);
  });
  const end = () => { if (L.painting) { L.painting = false; save(); } };
  kbd.addEventListener('pointerup', end);
  kbd.addEventListener('pointercancel', end);
  kbd.addEventListener('contextmenu', (e) => e.preventDefault());
  kbd.addEventListener('keydown', (e) => {
    const k = e.target.closest('.k');
    if (!k) return;
    if (L.pickKeys && (e.key === ' ' || e.key === 'Enter')) { e.preventDefault(); toggleIndicator(Number(k.dataset.led)); return; }
    if (lightCfg().mode !== 'Custom') return;
    if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); L.erase = false; paintKey(k); save(); }
    if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); L.erase = true; paintKey(k); save(); }
  });
}

function paintKey(btn) {
  const led = Number(btn.dataset.led);
  const keys = lightCfg().keys;
  if (L.erase) delete keys[led]; else keys[led] = L.paint;
  drawStatic();
  $('kbd-readout').textContent = `${labelOf(led)} → ${L.erase ? 'off' : L.paint.toUpperCase()}`;
}

function toggleIndicator(led) {
  const list = lightCfg().indicatorKeys;
  const i = list.indexOf(led);
  if (i >= 0) list.splice(i, 1); else list.push(led);
  save();
  renderModeColor();
  redraw();
}

function drawKey(led, hex, strength) {
  const k = L.keyEls.get(led);
  if (!k) return;
  if (!hex || strength <= 0.01) { k.el.classList.remove('bright'); k.glow.style.background = 'transparent'; k.glow.style.boxShadow = 'none'; return; }
  const a = Math.min(1, strength);
  const n = parseInt(hex.slice(1), 16);
  const lum = (0.299 * (n >> 16) + 0.587 * ((n >> 8) & 255) + 0.114 * (n & 255)) / 255 * (0.25 + 0.75 * a);
  k.el.classList.toggle('bright', lum > 0.55);
  k.glow.style.background = hex;
  k.glow.style.opacity = (0.25 + 0.75 * a).toFixed(3);
  k.glow.style.boxShadow = `0 0 ${(6 * a).toFixed(1)}px ${hex}`;
}

// Final colour for a key: base lighting, then the knob mode colour on top (mirrors LightEngine).
function drawAll(fn) {
  const c = lightCfg();
  const mc = activeModeColor();
  const keysOverlay = c.modeColor === 'Keys' && c.mode !== 'Effect' && c.mode !== 'Keep';
  const ind = new Set(c.indicatorKeys);
  // Number key preview (static: animation is drawn by the keyboard itself).
  const nk = c.numberKey;
  const nLed = nk && nk.enabled && !isBuiltIn(c) ? numberLed(K.config.activeMode) : -1;
  for (const [led, k] of L.keyEls) {
    let [hex, s] = fn(k.key, led);
    if (keysOverlay && ind.has(led)) { hex = mc; s = 1; }
    if (led === nLed) { hex = mc; s = nk.brightness / 5; }
    drawKey(led, hex, s);
    k.el.classList.toggle('indicator', L.pickKeys && ind.has(led));
  }
}

function hueHex(h) {
  const f = (n) => { const k = (n + h / 30) % 12; const c = 0.5 - 0.5 * Math.max(-1, Math.min(k - 3, 9 - k, 1)); return Math.round(c * 255).toString(16).padStart(2, '0'); };
  return `#${f(0)}${f(8)}${f(4)}`;
}

function drawStatic() {
  const c = lightCfg();
  const W = L.layout.width;
  const all = c.modeColor === 'All' && c.mode !== 'Keep';
  if (all && !isLive(c.mode)) drawAll(() => [activeModeColor(), c.brightness / 5]);
  else if (c.mode === 'Custom') drawAll((k, led) => [c.keys[led] || null, c.brightness / 5]);
  else if (c.mode === 'Effect') {
    const hex = FX_PALETTE[c.color] && FX_PALETTE[c.color][1];
    drawAll((k) => [hex || hueHex(((k.x + k.w / 2) / W) * 300), c.brightness / 5]);
  } else if (c.mode === 'Keep') drawAll(() => [null, 0]);
}

// Live drawing in Sound mode mirrors LightEngine.SoundFrame (spectrum and pulse; ripple shows as pulse).
let soundT = 0;
function drawSound() {
  const c = lightCfg();
  const s = c.sound;
  const W = L.layout.width;
  const { level, bands } = L.sound;
  soundT += 0.06;
  const base = s.base / 100;
  const color = c.modeColor === 'All' ? activeModeColor() : s.color;
  drawAll((k) => {
    const kx = k.x + k.w / 2;
    let v;
    if (s.style === 'Spectrum') {
      const band = Math.min(15, Math.max(0, Math.floor((kx / W) * 16)));
      const rowFromBottom = 5 - Math.min(5, Math.round(k.y));
      v = Math.max(0, Math.min(1, (bands[band] - rowFromBottom / 6) * 6));
    } else v = level;
    v = Math.max(v, base);
    return [color === 'rainbow' ? hueHex(((kx / W) * 300 + soundT * 20) % 360) : color, v];
  });
  $('meter-fill').style.width = `${(level * 100).toFixed(1)}%`;
}

// Starry preview: same rise-then-fade model as LightEngine.StarryFrame.
function starryTick(now) {
  const c = lightCfg();
  if (K.page.kind !== 'lights' || c.mode !== 'Starry') { L.raf = 0; return; }
  const dt = Math.min(0.1, L.last ? (now - L.last) / 1000 : 0.016);
  L.last = now;
  const st = c.starry;
  const reduce = reduceMotion.matches;
  const speed = 0.45 + st.speed * 0.35, spawn = st.density * 3.2;
  if (!reduce) {
    let n = Math.floor(spawn * dt) + (Math.random() < spawn * dt % 1 ? 1 : 0);
    while (n-- > 0) {
      const k = L.layout.keys[Math.floor(Math.random() * L.layout.keys.length)];
      const s = L.stars.get(k.led);
      if (!s || s.v < 0.05) L.stars.set(k.led, { v: 0, up: true });
    }
    for (const s of L.stars.values()) {
      if (s.up) { s.v += dt * speed * 6; if (s.v >= 1) { s.v = 1; s.up = false; } } else s.v = Math.max(0, s.v - dt * speed);
    }
  }
  const color = c.modeColor === 'All' ? activeModeColor() : st.color;
  const base = st.base / 100;
  // Reduced motion: a still scatter of stars instead of twinkling.
  drawAll((k, led) => {
    const v = reduce ? ((led * 37) % 7 === 0 ? 0.9 : base) : Math.max(base, (L.stars.get(led) || { v: 0 }).v);
    return [color, v];
  });
  L.raf = reduce ? 0 : requestAnimationFrame(starryTick);
}

function redraw() {
  const m = lightCfg().mode;
  if (m === 'Sound') drawSound();
  else if (m === 'Starry') { if (!L.raf) { L.last = 0; L.raf = requestAnimationFrame(starryTick); } }
  else drawStatic();
}

// ---------- page ----------
function effectSelect(id, value, onPick) {
  const sel = $(id);
  if (!sel.options.length) for (const [n, name] of EFFECTS) sel.append(new Option(name, n));
  sel.value = String(value);
  sel.onchange = () => onPick(sel.value);
}

function pickEffect(v) {
  const c = lightCfg();
  if (v === STARRY1) c.mode = 'Starry';
  else { c.mode = 'Effect'; c.effect = Number(v); }
  saveNow();
  renderLights();
  $(c.mode === 'Starry' ? 'st-effect' : 'fx-effect').focus();
}

function renderLights() {
  if (!L.layout) return;
  if (!$('kbd').children.length) buildKeyboard();
  const c = lightCfg();
  const tab = c.mode === 'Starry' ? 'Effect' : c.mode;
  segment('light-mode', tab, (v) => {
    if (v === 'Effect' && c.mode === 'Starry') return;
    c.mode = v; saveNow(); renderLights();
  });
  $('lp-effect').hidden = c.mode !== 'Effect';
  $('lp-starry').hidden = c.mode !== 'Starry';
  $('lp-custom').hidden = c.mode !== 'Custom';
  $('lp-sound').hidden = c.mode !== 'Sound';
  $('kbd').classList.toggle('paintable', c.mode === 'Custom' && !L.pickKeys);
  $('kbd').classList.toggle('picking', L.pickKeys);
  $('meter').hidden = c.mode !== 'Sound';
  const hint = { Keep: 'KnobAssist leaves the keyboard’s lighting as it is.', Effect: 'Runs on the keyboard itself.',
    Starry: 'Drawn by KnobAssist in one colour.', Custom: 'Click or drag to paint.', Sound: '' };
  $('kbd-hint').textContent = L.pickKeys ? 'Click keys to add or remove them as indicator keys.' : hint[c.mode];
  $('kbd-readout').textContent = 'Your keyboard';

  if (c.mode === 'Effect') {
    effectSelect('fx-effect', c.effect, pickEffect);
    swatches('fx-colors', FX_PALETTE, (FX_PALETTE[c.color] || [])[1] || 'rainbow',
      (hex) => { c.color = Math.max(0, FX_PALETTE.findIndex((p) => (p[1] || 'rainbow') === hex)); save(); renderLights(); }, 'Effect colour');
    mountStepper('fx-bright', 'Brightness', c.brightness, (v) => `${v} of 5`, 1, 5, 1, (v) => { c.brightness = v; save(); drawStatic(); });
    mountStepper('fx-speed', 'Speed', c.speed, (v) => `${v} of 5`, 1, 5, 1, (v) => { c.speed = v; save(); });
    segment('fx-dir', c.direction, (v) => { c.direction = Number(v); save(); renderLights(); });
    $('fx-note').textContent = c.effect === 2
      ? 'The built-in starry effect only uses the keyboard’s preset colours. For any single colour, choose “Starry dots · one colour”.'
      : 'The keyboard’s own effects. Their colours are limited to the keyboard’s seven presets and rainbow.';
  }
  if (c.mode === 'Starry') {
    const st = c.starry;
    effectSelect('st-effect', STARRY1, pickEffect);
    swatches('st-swatches', PAINT.map((h) => [h, h]), st.color, (hex) => { st.color = hex; $('st-color').value = hex; save(); renderLights(); }, 'Star colour');
    $('st-color').value = st.color;
    $('st-color').oninput = (e) => { st.color = e.target.value; save(); };
    mountStepper('st-density', 'Stars', st.density, (v) => ['Few', 'Some', 'Medium', 'Many', 'Lots'][v - 1], 1, 5, 1, (v) => { st.density = v; save(); });
    mountStepper('st-speed', 'Twinkle speed', st.speed, (v) => `${v} of 5`, 1, 5, 1, (v) => { st.speed = v; save(); });
    mountStepper('st-base', 'Background glow', st.base, (v) => (v ? `${v}%` : 'Off'), 0, 40, 4, (v) => { st.base = v; save(); });
  }
  if (c.mode === 'Custom') {
    swatches('pk-swatches', PAINT.map((h) => [h, h]), L.paint, (hex) => { L.paint = hex; $('pk-color').value = hex; renderLights(); }, 'Paint colour');
    $('pk-color').oninput = (e) => { L.paint = e.target.value; renderLights(); };
    mountStepper('pk-bright', 'Brightness', c.brightness, (v) => `${v} of 5`, 1, 5, 1, (v) => { c.brightness = v; save(); drawStatic(); });
  }
  if (c.mode === 'Sound') {
    const s = c.sound;
    segment('snd-source', s.source, (v) => { s.source = v; saveNow(); renderLights(); setTimeout(() => send({ type: 'lightsStatus' }), 600); });
    segment('snd-style', s.style, (v) => { s.style = v; save(); renderLights(); });
    swatches('snd-swatches', [['Rainbow', null], ...PAINT.slice(0, 8).map((h) => [h, h])], s.color, (hex) => { s.color = hex; save(); renderLights(); }, 'Sound colour');
    $('snd-color').oninput = (e) => { s.color = e.target.value; save(); };
    mountStepper('snd-sens', 'Sensitivity', s.sensitivity, (v) => `${v} of 10`, 1, 10, 1, (v) => { s.sensitivity = v; save(); });
    mountStepper('snd-base', 'Glow when quiet', s.base, (v) => (v ? `${v}%` : 'Off'), 0, 40, 4, (v) => { s.base = v; save(); });
  }
  renderModeColor();
  setMeter(c.mode === 'Sound');
  redraw();
  send({ type: 'lightsStatus' });
}

// Mirrors LightEngine.IsBuiltIn: lighting that runs inside the keyboard (single keys can't be recoloured).
const isBuiltIn = (c) => c.mode === 'Keep' || (c.mode === 'Effect' && c.modeColor !== 'All');
const NUMBER_LABELS = ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0'];
function numberLed(i) {
  if (i < 0 || i >= NUMBER_LABELS.length) return -1;
  const k = L.layout.keys.find((k) => k.label === NUMBER_LABELS[i] && Math.round(k.y) === 1);
  return k ? k.led : -1;
}

function renderNumberKey() {
  const c = lightCfg();
  const nk = c.numberKey;
  $('nk-on').checked = nk.enabled;
  $('nk-on').onchange = (e) => { nk.enabled = e.target.checked; saveNow(); renderLights(); };
  for (const r of document.querySelectorAll('.nk-more')) r.hidden = !nk.enabled;
  segment('nk-effect', nk.effect, (v) => { nk.effect = v; save(); renderNumberKey(); redraw(); });
  mountStepper('nk-bright', 'Key brightness', nk.brightness, (v) => `${v} of 5`, 1, 5, 1, (v) => { nk.brightness = v; save(); redraw(); });
  $('nk-flash').checked = nk.flashOverBuiltIn;
  $('nk-flash').onchange = (e) => { nk.flashOverBuiltIn = e.target.checked; saveNow(); renderNumberKey(); };
  const i = K.config.activeMode;
  const label = i < 10 ? NUMBER_LABELS[i] : null;
  $('nk-on-sub').textContent = label
    ? `Now: ${label} in ${K.config.modes[i] ? K.config.modes[i].name : 'this mode'}’s colour. 1 for the first mode, 2 for the second, and so on.`
    : '1 for the first mode, 2 for the second, and so on (up to 10 modes).';
  let note = '';
  if (nk.enabled && isBuiltIn(c)) {
    note = nk.flashOverBuiltIn
      ? 'The keyboard’s own effects run inside the keyboard, so one key can’t stay recoloured on top of them. KnobAssist flashes the number key on each mode change, then the keyboard goes back to its effect.'
      : 'The keyboard’s own effects run inside the keyboard, so one key can’t stay recoloured on top of them. Use Per key, Starry or Sound to keep the number key lit, or turn on the flash.';
  } else if (nk.enabled && nk.effect !== 'Solid' && c.mode === 'Custom') {
    note = 'Breathe and Blink are streamed while KnobAssist runs. If it quits, the number key stays lit, solid.';
  } else if (nk.enabled) note = 'Works over the USB cable and the 2.4 GHz dongle. The keyboard’s lighting can’t be changed over Bluetooth.';
  $('nk-note').textContent = note;
}

function renderModeColor() {
  renderNumberKey();
  const c = lightCfg();
  segment('mc-where', c.modeColor, (v) => { c.modeColor = v; if (v !== 'Keys') L.pickKeys = false; saveNow(); renderLights(); });
  $('mc-keys-row').hidden = c.modeColor !== 'Keys';
  $('mc-keys-list').textContent = c.indicatorKeys.length ? c.indicatorKeys.map(labelOf).join(', ') : 'None chosen';
  const pick = $('mc-pick');
  pick.textContent = L.pickKeys ? 'Done' : 'Choose Keys';
  pick.setAttribute('aria-pressed', String(L.pickKeys));
  pick.onclick = () => { L.pickKeys = !L.pickKeys; renderLights(); };

  // One row per mode: name + its colour.
  const box = $('mc-modes');
  box.replaceChildren();
  box.hidden = c.modeColor === 'Off' && !c.numberKey.enabled;
  K.config.modes.forEach((m, i) => {
    const row = document.createElement('div');
    row.className = 'row';
    const label = document.createElement('span');
    label.className = 'row-label';
    label.innerHTML = '<span></span><span class="row-sub"></span>';
    label.firstChild.textContent = m.name;
    label.lastChild.textContent = i === K.config.activeMode ? 'Active now' : '';
    const tools = document.createElement('div');
    tools.className = 'paint-tools';
    const sw = document.createElement('div');
    sw.className = 'swatches';
    sw.setAttribute('role', 'radiogroup');
    const cur = modeColorOf(i);
    swatches(sw, PAINT.slice(0, 8).map((h) => [h, h]), cur, (hex) => { m.color = hex; save(); renderModeColor(); redraw(); }, `${m.name} colour`, true);
    const pickWrap = document.createElement('label');
    pickWrap.className = 'color-pick small';
    pickWrap.title = 'Any colour';
    const inp = document.createElement('input');
    inp.type = 'color'; inp.value = cur; inp.setAttribute('aria-label', `Pick any colour for ${m.name}`);
    inp.oninput = () => { m.color = inp.value; save(); redraw(); };
    inp.onchange = () => renderModeColor();
    pickWrap.append(inp);
    tools.append(sw, pickWrap);
    row.append(label, tools);
    box.append(row);
  });

  let note;
  if (c.modeColor === 'Off' && c.numberKey.enabled) note = 'These colours are used for the mode number key below.';
  else if (c.modeColor === 'Off') note = 'Give each knob mode its own colour, shown on a few keys or the whole keyboard.';
  else if (c.mode === 'Keep') note = 'Choose Effect, Per key, Starry or Sound above first. With “Don’t change”, KnobAssist never writes to the keyboard.';
  else if (c.modeColor === 'Keys' && c.mode === 'Effect')
    note = 'Built-in effects run inside the keyboard, so single keys can’t be recoloured on top of them. Use Per key, Starry or Sound, or show the colour on the whole keyboard.';
  else if (c.modeColor === 'Keys') note = 'The indicator keys show the colour of the mode in use, including per-app modes. Del and Home sit next to the knob.';
  else note = 'The whole keyboard takes the colour of the mode in use, including per-app modes.';
  $('mc-note').textContent = note;
}

function setMeter(on) {
  const want = on && K.page.kind === 'lights';
  if (want === L.meterOn) return;
  L.meterOn = want;
  send({ type: 'soundMeter', on: want });
  if (!want) L.sound = { level: 0, bands: new Array(16).fill(0) };
}

function onLightsStatus(msg) {
  const badge = $('lights-conn');
  badge.classList.toggle('ok', msg.connected);
  $('lights-conn-text').textContent = msg.connected ? 'Keyboard connected' : 'Not connected';
  badge.title = msg.status || '';
  const c = lightCfg();
  if (c && c.mode === 'Sound') {
    $('snd-note').textContent = msg.soundError
      ? msg.soundError
      : `Listening to ${msg.soundDevice || (c.sound.source === 'Microphone' ? 'the microphone' : 'the PC’s audio')}. Sound is analysed on this PC as it plays and is never recorded or saved.`;
  }
  if (!msg.connected && c && c.mode !== 'Keep' && !L.pickKeys) $('kbd-hint').textContent = msg.status || '';
}

function onSound(msg) {
  if (lightCfg().mode !== 'Sound') return;
  L.sound = msg;
  const pct = Math.round(msg.level * 100);
  $('kbd-readout').textContent = pct > 2 ? `Hearing sound · ${pct}%` : 'Quiet';
  drawSound();
}

// Quick fills
$('pk-fill').addEventListener('click', () => { for (const k of L.layout.keys) lightCfg().keys[k.led] = L.paint; saveNow(); drawStatic(); });
$('pk-clear').addEventListener('click', () => { lightCfg().keys = {}; saveNow(); drawStatic(); });
$('pk-rainbow').addEventListener('click', () => {
  for (const k of L.layout.keys) lightCfg().keys[k.led] = hueHex(((k.x + k.w / 2) / L.layout.width) * 330);
  saveNow(); drawStatic();
});
$('pk-wasd').addEventListener('click', () => {
  const keys = {};
  for (const k of L.layout.keys) keys[k.led] = '#1c1c40';
  for (const k of L.layout.keys) if (['W', 'A', 'S', 'D', 'Space', 'Shift', 'Ctrl'].includes(k.label)) keys[k.led] = '#ff3b30';
  for (const k of L.layout.keys) if (['Esc', '1', '2', '3', '4', 'Q', 'E', 'R'].includes(k.label)) keys[k.led] = '#ff9500';
  lightCfg().keys = keys; saveNow(); drawStatic();
});
