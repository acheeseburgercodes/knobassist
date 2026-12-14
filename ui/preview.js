// Preview window inside the knob figure. It shows what an action would do (a page
// scrolling, zooming, keys being pressed, a macro stepping through) without sending
// any input. Driven by the dial's single animation loop (living-ui rule M: one loop).
(() => {
  const doc = document.getElementById('doc');
  const inner = document.getElementById('doc-inner');
  const overlay = document.getElementById('pane-overlay');
  const levelEl = document.getElementById('pane-level');
  const levelIcon = document.getElementById('pane-level-icon');
  const fill = document.getElementById('pane-fill');

  // A simple "document": text lines and image blocks, drawn twice so vertical scroll can wrap.
  const pattern = [70, 92, 84, 'b', 60, 88, 76, 95, 'b', 66, 90, 52, 80];
  function buildDoc() {
    inner.replaceChildren();
    for (let copy = 0; copy < 2; copy++)
      for (const w of pattern) {
        const d = document.createElement('div');
        if (w === 'b') { d.className = 'doc-block'; d.style.width = '62%'; }
        else { d.className = 'doc-line'; d.style.width = `${w * 0.6}%`; }
        inner.append(d);
      }
  }
  buildDoc();

  const STEP = 26; // px per scroll notch
  const s = {
    clock: 0,
    y: 12, ty: 12, x: 0, tx: 0, z: 1, tz: 1,
    ovAt: -10, ovHold: 1.2,
    macro: null, // { times: [t0, t1...], els: [...] }
    lvl: 0, tlvl: 0, lvlAt: -10, lvlOn: false,
  };
  const half = () => inner.scrollHeight / 2 || 300;

  const ICON = {
    play: '<path d="M5 3.5v9l7.5-4.5z" fill="currentColor" stroke="none"/>',
    next: '<path d="M3.5 4v8l6-4zM11.5 4v8" fill="currentColor"/>',
    prev: '<path d="M12.5 4v8l-6-4zM4.5 4v8" fill="currentColor"/>',
    volUp: '<path d="M2.5 6.2h2.2L8 3.5v9L4.7 9.8H2.5z"/><path d="M10.5 5.8a3 3 0 010 4.4M12.3 4a5.5 5.5 0 010 8"/>',
    volDown: '<path d="M2.5 6.2h2.2L8 3.5v9L4.7 9.8H2.5z"/><path d="M10.5 5.8a3 3 0 010 4.4"/>',
    mute: '<path d="M2.5 6.2h2.2L8 3.5v9L4.7 9.8H2.5z"/><path d="M10.5 6l4 4M14.5 6l-4 4"/>',
    sun: '<circle cx="8" cy="8" r="2.6"/><path d="M8 1.8v1.4M8 12.8v1.4M1.8 8h1.4M12.8 8h1.4M3.6 3.6l1 1M11.4 11.4l1 1M3.6 12.4l1-1M11.4 4.6l1-1"/>',
    none: '<path d="M4 8h8"/>',
  };
  const svg = (p) => `<svg viewBox="0 0 16 16">${p}</svg>`;

  function showOverlay(html, hold = 1.2) {
    overlay.innerHTML = html;
    s.ovAt = s.clock;
    s.ovHold = hold;
    s.macro = null;
  }

  function capsHtml(combo) {
    return '<div class="caps">' + combo.split('+').filter(Boolean)
      .map((t) => `<kbd class="cap">${escapeHtml(prettyKey(t))}</kbd>`).join('<span class="cap-plus">+</span>') + '</div>';
  }
  const escapeHtml = (t) => t.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  function stepText(st) {
    if (st.kind === 'Keys') return prettyCombo(st.value) || 'Shortcut';
    if (st.kind === 'Text') return `Type “${st.value}”`;
    if (st.kind === 'Delay') return `Wait ${st.ms} ms`;
    return `Run ${st.value}`;
  }

  function showMacro(macro) {
    const steps = (macro ? macro.steps : []).slice(0, 6);
    if (!steps.length) return showOverlay(`<div class="big">${svg(ICON.none)}</div>`);
    overlay.innerHTML = '<div class="msteps">' + steps.map((st) => `<div class="mstep">${escapeHtml(stepText(st))}</div>`).join('') + '</div>';
    // Each step gets its own beat; waits are shown at half speed, capped, so the preview stays short.
    let t = 0;
    const times = steps.map((st) => { const at = t; t += st.kind === 'Delay' ? Math.min(0.8, st.ms / 2000) + 0.15 : 0.32; return at; });
    s.ovAt = s.clock;
    s.ovHold = t + 0.6;
    s.macro = { times, els: [...overlay.querySelectorAll('.mstep')], lit: -1 };
  }

  function showLevel(kind, value) {
    levelIcon.innerHTML = svg(kind === 'brightness' ? ICON.sun : ICON.volUp);
    if (value != null) s.tlvl = value;
    s.lvlOn = true;
    s.lvlAt = s.clock;
  }

  // action: { type, amount, text }. ctx: { triggerKey, macro }.
  function show(action, ctx = {}) {
    const n = Math.max(1, action.amount || 1);
    switch (action.type) {
      case 'ScrollDown': s.ty -= STEP * n; break;
      case 'ScrollUp': s.ty += STEP * n; break;
      case 'ScrollRight': s.tx = Math.max(-120, s.tx - 30 * n); break;
      case 'ScrollLeft': s.tx = Math.min(0, s.tx + 30 * n); break;
      case 'ZoomIn': s.tz = Math.min(1.8, s.tz * Math.pow(1.12, n)); break;
      case 'ZoomOut': s.tz = Math.max(0.6, s.tz / Math.pow(1.12, n)); break;
      case 'KeyCombo': showOverlay(action.text ? capsHtml(action.text) : `<div class="big">${svg(ICON.none)}</div>`); break;
      case 'PassThrough': showOverlay(capsHtml(ctx.triggerKey || 'Key')); break;
      case 'RunCommand': showOverlay(`<div class="cmd">› ${escapeHtml(action.text || 'no command set')}</div>`, 1.6); break;
      case 'Macro': showMacro(ctx.macro); break;
      case 'MediaPlayPause': showOverlay(`<div class="big">${svg(ICON.play)}</div>`); break;
      case 'MediaNext': showOverlay(`<div class="big">${svg(ICON.next)}</div>`); break;
      case 'MediaPrev': showOverlay(`<div class="big">${svg(ICON.prev)}</div>`); break;
      case 'VolumeUp': showOverlay(`<div class="big">${svg(ICON.volUp)}</div>`, 0.9); break;
      case 'VolumeDown': showOverlay(`<div class="big">${svg(ICON.volDown)}</div>`, 0.9); break;
      case 'Mute': showOverlay(`<div class="big">${svg(ICON.mute)}</div>`, 0.9); break;
      case 'BrightnessUp': case 'BrightnessDown': showLevel('brightness', null); break;
      case 'None': showOverlay(`<div class="big">${svg(ICON.none)}</div>`, 0.7); break;
      default: break; // mode changes: the page itself slides
    }
    // Keep the scroll offset inside one copy of the document so it can wrap forever.
    const h = half();
    while (s.ty < -h) { s.ty += h; s.y += h; }
    while (s.ty > 12) { s.ty -= h; s.y -= h; }
  }

  function tick(dt, calm) {
    s.clock += dt;
    s.y = LivingUI.follow(s.y, s.ty, dt, 0.12, calm);
    s.x = LivingUI.follow(s.x, s.tx, dt, 0.12, calm);
    s.z = LivingUI.follow(s.z, s.tz, dt, 0.14, calm);
    doc.style.transform = `scale(${s.z.toFixed(4)})`;
    inner.style.transform = `translate(${s.x.toFixed(1)}px, ${s.y.toFixed(1)}px)`;

    // Overlay envelope: quick rise, hold, gentle fade.
    const age = s.clock - s.ovAt;
    const rise = calm ? 1 : LivingUI.smooth(0, 0.09, age);
    const fade = 1 - LivingUI.smooth(s.ovHold, s.ovHold + 0.25, age);
    const op = Math.max(0, Math.min(rise, fade));
    overlay.style.opacity = op.toFixed(3);
    overlay.style.transform = op > 0 && !calm ? `scale(${(0.94 + 0.06 * rise).toFixed(4)})` : '';

    if (s.macro) {
      let lit = -1;
      s.macro.times.forEach((t, i) => { if (age >= t) lit = i; });
      if (lit !== s.macro.lit) {
        s.macro.els.forEach((el, i) => { el.classList.toggle('on', i === lit); });
        s.macro.lit = lit;
      }
    }

    // Level bar (brightness): follows the real level the host reports.
    s.lvl = LivingUI.follow(s.lvl, s.tlvl, dt, 0.12, calm);
    fill.style.width = `${s.lvl.toFixed(1)}%`;
    const lvlAge = s.clock - s.lvlAt;
    const lvlVisible = s.lvlOn && lvlAge < 2.2;
    levelEl.hidden = !lvlVisible;
    if (!lvlVisible) s.lvlOn = false;

    return s.y !== s.ty || s.x !== s.tx || s.z !== s.tz || op > 0 || lvlVisible || s.lvl !== s.tlvl;
  }

  // Back to a neutral document when switching modes.
  function reset() {
    s.ty = s.y = 12; s.tx = s.x = 0; s.tz = s.z = 1; s.ovAt = -10; s.lvlOn = false;
    overlay.style.opacity = '0';
  }

  window.Pane = { show, tick, reset, level: (kind, v) => { s.tlvl = v; if (s.lvlOn) s.lvlAt = s.clock; } };
})();
