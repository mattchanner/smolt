// The home page's pagers (the examples also turn by themselves), the docs' contents button on
// narrow screens, and the "On this page" list following the reader.

(() => {
  const TURN_SECONDS = 8;

  // A pager: a title and caption per slide, previous and next buttons, and a dot per slide
  // (tabs). With data-turn it turns by itself until someone uses it.
  for (const pager of document.querySelectorAll("[data-carousel]")) {
    const tabs = [...pager.querySelectorAll('[role="tab"]')];
    const panels = tabs.map((tab) => document.getElementById(tab.getAttribute("aria-controls")));
    const heads = [...pager.querySelectorAll(".slide-head")];
    let timer = null;
    let paused = false;

    const current = () => tabs.findIndex((tab) => tab.getAttribute("aria-selected") === "true");
    const show = (index, focus) => {
      index = (index + tabs.length) % tabs.length;
      tabs.forEach((tab, i) => {
        const selected = i === index;
        tab.setAttribute("aria-selected", String(selected));
        tab.tabIndex = selected ? 0 : -1;
        panels[i].hidden = !selected;
        heads[i].hidden = !selected;
      });
      if (focus) tabs[index].focus();
      // Restart the coral fill of the current dot.
      pager.classList.remove("turning");
      void pager.offsetWidth;
      if (timer) pager.classList.add("turning");
    };

    const stop = () => {
      clearInterval(timer);
      timer = null;
      pager.classList.remove("turning", "paused");
    };
    const step = (by) => () => { stop(); show(current() + by, false); };
    pager.querySelector(".prev").addEventListener("click", step(-1));
    pager.querySelector(".next").addEventListener("click", step(1));

    tabs.forEach((tab, i) => {
      tab.addEventListener("click", () => { stop(); show(i, false); });
      tab.addEventListener("keydown", (event) => {
        const moves = { ArrowRight: 1, ArrowLeft: -1, Home: -current(), End: tabs.length - 1 - current() };
        if (!(event.key in moves)) return;
        event.preventDefault();
        stop();
        show(current() + moves[event.key], true);
      });
    });

    if (pager.hasAttribute("data-turn") && !matchMedia("(prefers-reduced-motion: reduce)").matches) {
      const start = () => {
        clearInterval(timer);
        timer = setInterval(() => { if (!paused) show(current() + 1, false); }, TURN_SECONDS * 1000);
      };
      pager.style.setProperty("--turn", `${TURN_SECONDS}s`);
      start();
      pager.classList.add("turning");
      // Hold still while someone reads or copies the code.
      const hold = (value) => () => {
        if (!timer) return;
        paused = value;
        pager.classList.toggle("paused", value);
        // The interval keeps its own time, so carrying on gives the full time again.
        if (!value) { start(); show(current(), false); }
      };
      pager.addEventListener("mouseenter", hold(true));
      pager.addEventListener("mouseleave", hold(false));
      pager.addEventListener("focusin", hold(true));
      pager.addEventListener("focusout", hold(false));
    }
  }

  const menu = document.querySelector(".menu");
  const sidebar = document.getElementById("sidebar");
  if (menu && sidebar) {
    menu.addEventListener("click", () => {
      const open = sidebar.classList.toggle("open");
      menu.setAttribute("aria-expanded", String(open));
    });
  }

  const toc = [...document.querySelectorAll(".toc a")];
  if (toc.length && "IntersectionObserver" in window) {
    const byId = new Map(toc.map((a) => [decodeURIComponent(a.hash.slice(1)), a]));
    const headings = [...byId.keys()].map((id) => document.getElementById(id)).filter(Boolean);
    const observer = new IntersectionObserver(() => {
      const above = headings.filter((h) => h.getBoundingClientRect().top < window.innerHeight * 0.3);
      const here = above.at(-1) ?? headings[0];
      toc.forEach((a) => a.classList.toggle("here", byId.get(here.id) === a));
    }, { rootMargin: "0px 0px -70% 0px" });
    headings.forEach((h) => observer.observe(h));
  }
})();
