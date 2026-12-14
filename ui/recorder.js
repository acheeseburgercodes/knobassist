// Shortcut recorder. Keys are captured by the host's low-level keyboard hook, so
// system combos like Win+D or Alt+Tab are recorded instead of being acted on.
const PRETTY = {
  ctrl: 'Ctrl', shift: 'Shift', alt: 'Alt', win: 'Win', esc: 'Esc', enter: 'Enter', tab: 'Tab',
  space: 'Space', backspace: 'Backspace', delete: 'Delete', insert: 'Insert', home: 'Home', end: 'End',
  pageup: 'Page Up', pagedown: 'Page Down', left: '←', right: '→', up: '↑', down: '↓',
  plus: '=', minus: '-', comma: ',', period: '.', printscreen: 'Print Screen', capslock: 'Caps Lock',
  menu: 'Menu', volumeup: 'Volume Up', volumedown: 'Volume Down', mute: 'Mute',
  playpause: 'Play/Pause', nexttrack: 'Next Track', prevtrack: 'Previous Track', stop: 'Stop',
};
const prettyKey = (t) => PRETTY[t.toLowerCase()] || (t.length <= 3 ? t.toUpperCase() : t.replace(/^NumPad/i, 'Num '));
const prettyCombo = (combo) => (combo || '').split('+').filter(Boolean).map(prettyKey).join(' + ');

function capsInto(el, combo) {
  el.replaceChildren();
  combo.split('+').filter(Boolean).forEach((t, i) => {
    if (i) { const p = document.createElement('span'); p.className = 'cap-plus'; p.textContent = '+'; p.setAttribute('aria-hidden', 'true'); el.append(p); }
    const c = document.createElement('kbd'); c.className = 'cap'; c.textContent = prettyKey(t); el.append(c);
  });
}

const Recorder = {
  active: null, // { kind: 'combo' | 'sequence', onKey, onEnd }

  // Listen for one shortcut. onDone(combo) or onCancel().
  listenCombo(onDone, onCancel) {
    this.stop(false);
    let got = false;
    this.active = {
      kind: 'combo',
      onKey: (r) => { got = true; onDone(r.combo); },
      onEnd: () => { if (!got && onCancel) onCancel(); },
    };
    send({ type: 'recordStart', kind: 'combo' });
  },
  // Record a stream of keys until stop(). onKey({combo, ch, gap}).
  listenSequence(onKey, onEnd) {
    this.stop(false);
    this.active = { kind: 'sequence', onKey, onEnd: () => onEnd && onEnd() };
    send({ type: 'recordStart', kind: 'sequence' });
  },
  stop(notifyHost = true) {
    if (!this.active) return;
    if (notifyHost) send({ type: 'recordStop' });
  },
  // Host messages.
  recorded(msg) { if (this.active) this.active.onKey(msg); },
  ended(msg) {
    const a = this.active;
    this.active = null;
    if (a) a.onEnd(!!msg.cancelled);
  },

  // A button showing the shortcut as key caps; click it and press keys to change it.
  chip(combo, label, onChange) {
    const row = document.createElement('div');
    row.className = 'recorder-row';
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'recorder';
    const show = (c) => {
      if (c) { capsInto(b, c); b.setAttribute('aria-label', `${label}: ${prettyCombo(c)}. Click to record a new shortcut.`); }
      else { b.innerHTML = '<span class="placeholder">Click to record a shortcut</span>'; b.setAttribute('aria-label', `${label}: none. Click to record.`); }
    };
    show(combo);
    b.addEventListener('click', () => {
      if (b.classList.contains('listening')) { Recorder.stop(); return; }
      b.classList.add('listening');
      b.innerHTML = '<span class="placeholder">Press keys… (Esc cancels)</span>';
      Recorder.listenCombo(
        (c) => { b.classList.remove('listening'); show(c); onChange(c); },
        () => { b.classList.remove('listening'); show(combo); }
      );
    });
    b.addEventListener('blur', () => {
      if (b.classList.contains('listening')) { Recorder.stop(); }
    });
    row.append(b);
    if (combo) {
      const clr = document.createElement('button');
      clr.type = 'button'; clr.className = 'icon-btn'; clr.setAttribute('aria-label', 'Clear shortcut');
      clr.innerHTML = '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4.5 4.5l7 7M11.5 4.5l-7 7"/></svg>';
      clr.addEventListener('click', () => onChange(''));
      row.append(clr);
    }
    return row;
  },
};
