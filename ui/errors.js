// Keep the last script error so the host's screenshot check can report it.
window.addEventListener('error', (e) => { window.__err = `${e.message} @ ${e.filename}:${e.lineno}`; });
window.addEventListener('unhandledrejection', (e) => { window.__err = String(e.reason); });
