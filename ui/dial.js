// Live knob figure. One state model drives the rotation, the lit side, the press
// pulse and the readout (living-ui rules M, T, F, W). The loop sleeps when settled.
// Input: drag the knob (or its dot), scroll the wheel over it, click a side, or use
// the arrow keys / Space. Every detent runs the shown mode's action for real.
(() => {
  const stage = document.getElementById('stage');
  const svg = stage.querySelector('svg.dial');
  const rot = document.getElementById('knob-rot');
  const knob = document.getElementById('knob');
  const ring = document.getElementById('press-ring');
  const parts = {
    0: document.getElementById('side-right'),
    1: document.getElementById('side-left'),
    2: document.getElementById('knob-cap'),
  };
  const modeEl = document.getElementById('fig-mode');
  const words = LivingUI.readout(document.getElementById('readout'), { live: document.getElementById('live') });

  const ticks = document.getElementById('ticks');
  for (let i = 0; i < 24; i++) {
    const a = (i / 24) * Math.PI * 2;
    const l = document.createElementNS('http://www.w3.org/2000/svg', 'line');
    l.setAttribute('class', 'tick');
    l.setAttribute('x1', 120 + Math.cos(a) * 46); l.setAttribute('y1', 120 + Math.sin(a) * 46);
    l.setAttribute('x2', 120 + Math.cos(a) * 52); l.setAttribute('y2', 120 + Math.sin(a) * 52);
    ticks.append(l);
  }

  const DETENT = 24;   // degrees per knob step
  const LIT_FOR = 2.4; // seconds a side stays lit after the last event
  const state = { angle: 0, target: 0, pressAt: -1, lit: null, litAt: -1, clock: 0, text: 'Turn the knob', dragging: false };

  const run = LivingUI.loop(stage, (dt, calm) => {
    state.clock += dt;
    // While dragging the dial tracks the pointer closely; otherwise it eases into the detent.
    state.angle = LivingUI.follow(state.angle, state.target, dt, state.dragging ? 0.04 : 0.14, calm);
    rot.setAttribute('transform', `rotate(${state.angle.toFixed(2)} 120 120)`);

    const b = calm || state.pressAt < 0 ? 0 : LivingUI.burst(state.clock - state.pressAt, 0.07, 0.16);
    ring.style.opacity = b.toFixed(3);
    knob.setAttribute('transform', b ? `translate(120 120) scale(${(1 - 0.035 * b).toFixed(4)}) translate(-120 -120)` : '');

    const litLive = state.lit !== null && (state.dragging || state.clock - state.litAt < LIT_FOR);
    if (!litLive && state.lit !== null) { state.lit = null; LivingUI.focusOne(stage, null); }
    words.say(state.text);
    const paneMoving = window.Pane ? window.Pane.tick(dt, calm) : false;
    return state.dragging || state.angle !== state.target || b > 0 || litLive || paneMoving;
  });

  function wrapAngles() {
    if (Math.abs(state.target) > 3600) {
      const s = Math.sign(state.target) * 3600;
      state.angle -= s; state.target -= s;
    }
  }

  // slot: 0 right, 1 left, 2 press. rotate=false when a drag already moved the dial.
  function show(slot, text, mode, rotate = true) {
    if (rotate && slot === 0) state.target += DETENT;
    else if (rotate && slot === 1) state.target -= DETENT;
    if (slot === 2) state.pressAt = state.clock;
    wrapAngles();
    state.lit = slot;
    state.litAt = state.clock;
    state.text = text;
    if (mode != null) modeEl.textContent = mode;
    LivingUI.focusOne(stage, parts[slot]);
    words.phase(text);
    run.kick();
  }

  const turn = (slot, rotate) => window.KnobApp && window.KnobApp.turn(slot, rotate);

  // ---- keyboard ----
  stage.addEventListener('keydown', (e) => {
    const map = { ArrowRight: 0, ArrowUp: 0, ArrowLeft: 1, ArrowDown: 1, ' ': 2, Enter: 2 };
    if (e.key in map) { e.preventDefault(); turn(map[e.key], true); }
    if (e.key === 'Escape') { state.lit = null; LivingUI.focusOne(stage, null); }
  });

  // ---- pointer: drag the knob, or click a side / the cap ----
  const geom = () => {
    const r = svg.getBoundingClientRect();
    return { cx: r.left + r.width / 2, cy: r.top + r.height / 2, scale: r.width / 240 };
  };
  const angleAt = (e, g) => (Math.atan2(e.clientY - g.cy, e.clientX - g.cx) * 180) / Math.PI;
  let drag = null;

  stage.addEventListener('pointerdown', (e) => {
    if (e.button !== 0) return;
    const g = geom();
    const dist = Math.hypot(e.clientX - g.cx, e.clientY - g.cy) / g.scale;
    drag = { g, onKnob: dist <= 64 && dist >= 14, onCap: dist < 14, last: angleAt(e, g), acc: 0, moved: 0, x: e.clientX };
    if (drag.onKnob) {
      state.dragging = true;
      stage.setPointerCapture(e.pointerId);
      stage.classList.add('grabbing');
      run.kick();
    }
  });

  stage.addEventListener('pointermove', (e) => {
    if (!drag || !drag.onKnob) return;
    const a = angleAt(e, drag.g);
    let d = a - drag.last;
    if (d > 180) d -= 360;
    if (d < -180) d += 360;
    drag.last = a;
    drag.moved += Math.abs(d);
    drag.acc += d;
    state.target += d;
    while (drag.acc >= DETENT) { drag.acc -= DETENT; turn(0, false); }
    while (drag.acc <= -DETENT) { drag.acc += DETENT; turn(1, false); }
    run.kick();
  });

  const endDrag = (e, cancelled) => {
    if (!drag) return;
    const d = drag;
    drag = null;
    if (d.onKnob) {
      state.dragging = false;
      stage.classList.remove('grabbing');
      // Settle into the nearest detent.
      state.target = Math.round(state.target / DETENT) * DETENT;
      if (!cancelled && d.moved < 3) turn(2, false); // a tap on the knob is a press
      run.kick();
      return;
    }
    if (cancelled) return;
    if (d.onCap) return turn(2, false);
    // Only clicks on the dial's own sides count; the preview window ignores clicks.
    const r = svg.getBoundingClientRect();
    if (e.clientX < r.left - 8 || e.clientX > r.right + 8 || e.clientY < r.top || e.clientY > r.bottom) return;
    const dx = e.clientX - d.g.cx;
    if (dx < -8) turn(1, true);
    else if (dx > 8) turn(0, true);
  };
  stage.addEventListener('pointerup', (e) => endDrag(e, false));
  stage.addEventListener('pointercancel', (e) => endDrag(e, true));
  stage.addEventListener('focus', () => words.phase(state.text));

  window.Dial = {
    show,
    setMode: (m) => { modeEl.textContent = m; },
    reset: () => { state.text = 'Turn the knob'; state.lit = null; LivingUI.focusOne(stage, null); window.Pane && window.Pane.reset(); run.kick(); },
    kick: () => run.kick(),
  };
})();
