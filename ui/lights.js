// Lights & Sound page: keyboard map, built-in effects, per-key painting and sound-reactive lights.
const EFFECTS = [
  [1, 'Left and right ripples'], [2, 'Starry dots'], [3, 'Up and down ripples'], [4, 'Bidirectional burst'],
  [5, 'Spectrum cycle'], [6, 'Kaleidoscope'], [7, 'Static colour'], [8, 'Breathing'], [9, 'Cross'],
  [11, 'Single-key breathing'], [12, 'Scrolling picture'], [15, 'Top and bottom'], [16, 'Rain'],
  [17, 'Windmill'], [18, 'Sine wave'], [19, 'Galloping'],
];
// The keyboard's built-in effect palette (index = colour code).
const FX_PALETTE = [['Red', '#ff0000'], ['Green', '#00ff00'], ['Blue', '#0000ff'], ['Yellow', '#ffff00'],
  ['Magenta', '#ff00ff'], ['Cyan', '#00ffff'], ['White', '#ffffff'], ['Rainbow', null]];
const PAINT = ['#ff3b30', '#ff9500', '#ffcc00', '#34c759', '#00c7be', '#0a84ff', '#5e5ce6', '#bf5af2', '#ff2d55', '#ffffff'];

const L = { layout: null, keyEls: new Map(), paint: '#0a84ff', painting: false, erase: false, sound: { level: 0, bands: new Array(16).fill(0) }, meterOn: false };
const lightCfg = () => K.config.lighting;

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

function swatches(id, colors, selected, onPick, label) {
  const box = $(id);
  box.replaceChildren();
  colors.forEach(([name, hex]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'swatch' + (hex ? '' : ' rainbow');
    if (hex) b.style.background = hex;
    b.setAttribute('role', 'radio');
    b.setAttribute('aria-checked', String(selected === (hex || 'rainbow')));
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
    if (lightCfg().mode !== 'Custom') return;
    const k = e.target.closest('.k');
    if (!k) return;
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
    if (!k || lightCfg().mode !== 'Custom') return;
    if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); L.erase = false; paintKey(k); save(); }
    if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); L.erase = true; paintKey(k); save(); }
  });
}

function paintKey(btn) {
  const led = Number(btn.dataset.led);
  const keys = lightCfg().keys;
  if (L.erase) delete keys[led]; else keys[led] = L.paint;
  drawKey(led, L.erase ? null : L.paint, 1);
  $('kbd-readout').textContent = `${L.keyEls.get(led).key.label} → ${L.erase ? 'off' : L.paint.toUpperCase()}`;
}

function drawKey(led, hex, strength) {
  const k = L.keyEls.get(led);
  if (!k) return;
  if (!hex || strength <= 0.01) { k.el.classList.remove('bright'); k.glow.style.background = 'transparent'; k.glow.style.boxShadow = 'none'; return; }
  const a = Math.min(1, strength);
  // Dark legend on bright keys, light legend on dark ones.
  const n = parseInt(hex.slice(1), 16);
  const lum = (0.299 * (n >> 16) + 0.587 * ((n >> 8) & 255) + 0.114 * (n & 255)) / 255 * (0.25 + 0.75 * a);
  k.el.classList.toggle('bright', lum > 0.55);
  k.glow.style.background = hex;
  k.glow.style.opacity = (0.25 + 0.75 * a).toFixed(3);
  k.glow.style.boxShadow = `0 0 ${(6 * a).toFixed(1)}px ${hex}`;
}

function drawAll(fn) { for (const [led, k] of L.keyEls) { const [hex, s] = fn(k.key, led); drawKey(led, hex, s); } }

function hueHex(h) {
  const f = (n) => { const k = (n + h / 30) % 12; const c = 0.5 - 0.5 * Math.max(-1, Math.min(k - 3, 9 - k, 1)); return Math.round(c * 255).toString(16).padStart(2, '0'); };
  return `#${f(0)}${f(8)}${f(4)}`;
}

function drawStatic() {
  const c = lightCfg();
  const W = L.layout.width;
  if (c.mode === 'Custom') drawAll((k, led) => [c.keys[led] || null, c.brightness / 5]);
  else if (c.mode === 'Effect') {
    const hex = FX_PALETTE[c.color] && FX_PALETTE[c.color][1];
    drawAll((k) => [hex || hueHex(((k.x + k.w / 2) / W) * 300), c.brightness / 5]);
  } else if (c.mode === 'Keep') drawAll(() => [null, 0]);
}

// Live drawing in Sound mode mirrors LightEngine.SoundFrame (spectrum and pulse; ripple shows as pulse).
let soundT = 0;
function drawSound() {
  const s = lightCfg().sound;
  const W = L.layout.width;
  const { level, bands } = L.sound;
  soundT += 0.06;
  const base = s.base / 100;
  drawAll((k) => {
    const kx = k.x + k.w / 2;
    let v;
    if (s.style === 'Spectrum') {
      const band = Math.min(15, Math.max(0, Math.floor((kx / W) * 16)));
      const rowFromBottom = 5 - Math.min(5, Math.round(k.y));
      v = Math.max(0, Math.min(1, (bands[band] - rowFromBottom / 6) * 6));
    } else v = level;
    v = Math.max(v, base);
    const hex = s.color === 'rainbow' ? hueHex(((kx / W) * 300 + soundT * 20) % 360) : s.color;
    return [hex, v];
  });
  $('meter-fill').style.width = `${(level * 100).toFixed(1)}%`;
}

// ---------- page ----------
function renderLights() {
  if (!L.layout) return;
  if (!$('kbd').children.length) buildKeyboard();
  const c = lightCfg();
  segment('light-mode', c.mode, (v) => { c.mode = v; saveNow(); renderLights(); });
  ['effect', 'custom', 'sound'].forEach((p) => { $(`lp-${p}`).hidden = c.mode.toLowerCase() !== p; });
  $('kbd').classList.toggle('paintable', c.mode === 'Custom');
  $('meter').hidden = c.mode !== 'Sound';
  const hint = { Keep: 'KnobAssist leaves the keyboard’s lighting as it is.', Effect: 'Runs on the keyboard itself.', Custom: 'Click or drag to paint.', Sound: '' };
  $('kbd-hint').textContent = hint[c.mode];
  $('kbd-readout').textContent = 'Your keyboard';

  if (c.mode === 'Effect') {
    const sel = $('fx-effect');
    if (!sel.options.length) for (const [n, name] of EFFECTS) sel.append(new Option(name, n));
    sel.value = String(c.effect);
    sel.onchange = () => { c.effect = Number(sel.value); save(); };
    swatches('fx-colors', FX_PALETTE, (FX_PALETTE[c.color] || [])[1] || 'rainbow',
      (hex) => { c.color = Math.max(0, FX_PALETTE.findIndex((p) => (p[1] || 'rainbow') === hex)); save(); renderLights(); }, 'Effect colour');
    mountStepper('fx-bright', 'Brightness', c.brightness, (v) => `${v} of 5`, 1, 5, 1, (v) => { c.brightness = v; save(); drawStatic(); });
    mountStepper('fx-speed', 'Speed', c.speed, (v) => `${v} of 5`, 1, 5, 1, (v) => { c.speed = v; save(); });
    segment('fx-dir', c.direction, (v) => { c.direction = Number(v); save(); renderLights(); });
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
  setMeter(c.mode === 'Sound');
  if (c.mode !== 'Sound') drawStatic();
  send({ type: 'lightsStatus' });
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
  if (!msg.connected && c && c.mode !== 'Keep') $('kbd-hint').textContent = msg.status || '';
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
