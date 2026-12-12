// The home page's examples (tabs that also turn by themselves), the docs' contents button on
// narrow screens, and the "On this page" list following the reader.

(() => {
  const TURN_SECONDS = 8;

  for (const examples of document.querySelectorAll("[data-carousel]")) {
    const tabs = [...examples.querySelectorAll('[role="tab"]')];
    const panels = tabs.map((tab) => document.getElementById(tab.getAttribute("aria-controls")));
    let timer = null;

    const show = (index, focus) => {
      tabs.forEach((tab, i) => {
        const selected = i === index;
        tab.setAttribute("aria-selected", String(selected));
        tab.tabIndex = selected ? 0 : -1;
        panels[i].hidden = !selected;
      });
      if (focus) tabs[index].focus();
      // Restart the coral line under the new tab.
      examples.classList.remove("turning");
      void examples.offsetWidth;
      if (timer) examples.classList.add("turning");
    };
    const current = () => tabs.findIndex((tab) => tab.getAttribute("aria-selected") === "true");

    // Once someone picks an example, the examples stop turning by themselves.
    const stop = () => {
      clearInterval(timer);
      timer = null;
      examples.classList.remove("turning", "paused");
    };

    tabs.forEach((tab, i) => {
      tab.addEventListener("click", () => { stop(); show(i, false); });
      tab.addEventListener("keydown", (event) => {
        const moves = { ArrowRight: 1, ArrowLeft: -1, Home: -current(), End: tabs.length - 1 - current() };
        if (!(event.key in moves)) return;
        event.preventDefault();
        stop();
        show((current() + moves[event.key] + tabs.length) % tabs.length, true);
      });
    });

    if (!matchMedia("(prefers-reduced-motion: reduce)").matches) {
      let paused = false;
      examples.style.setProperty("--turn", `${TURN_SECONDS}s`);
      examples.classList.add("turning");
      timer = setInterval(() => { if (!paused) show((current() + 1) % tabs.length, false); }, TURN_SECONDS * 1000);
      // Hold still while someone reads or copies the code.
      const hold = (value) => () => {
        if (!timer) return;
        paused = value;
        examples.classList.toggle("paused", value);
      };
      examples.addEventListener("mouseenter", hold(true));
      examples.addEventListener("mouseleave", hold(false));
      examples.addEventListener("focusin", hold(true));
      examples.addEventListener("focusout", hold(false));
      // The interval keeps its own time, so a pause restarts it to give the full time again.
      examples.addEventListener("mouseleave", () => {
        if (!timer) return;
        clearInterval(timer);
        timer = setInterval(() => { if (!paused) show((current() + 1) % tabs.length, false); }, TURN_SECONDS * 1000);
        show(current(), false);
      });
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
