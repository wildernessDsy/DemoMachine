mergeInto(LibraryManager.library, {
  MachineBridge_Push: function (a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r, s, t, u) {
    try {
      if (typeof window.__pushMachine === "function") {
        window.__pushMachine(a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r, s, t, u);
      }
    } catch (err) {
      console.warn("MachineBridge_Push failed", err);
    }
  }
});
