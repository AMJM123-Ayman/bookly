// Small helpers the Razor components call through JS interop, plus two touches on the landing page.
window.bookly = {
  copy: (text) => navigator.clipboard.writeText(text),
};

// Soft spotlight that follows the pointer on feature tiles.
document.addEventListener("pointermove", (e) => {
  const tile = e.target instanceof Element ? e.target.closest(".tile") : null;
  if (!tile) return;
  const r = tile.getBoundingClientRect();
  tile.style.setProperty("--mx", `${e.clientX - r.left}px`);
  tile.style.setProperty("--my", `${e.clientY - r.top}px`);
}, { passive: true });

// The landing nav gets its background once the page scrolls.
const syncNav = () => document.querySelector(".nav")?.classList.toggle("solid", window.scrollY > 8);
window.addEventListener("scroll", syncNav, { passive: true });
document.addEventListener("DOMContentLoaded", syncNav);
