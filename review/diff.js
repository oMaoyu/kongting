"use strict";

const DiffView = (() => {
  const root = document.getElementById("diff");
  const pageSize = 96;
  let view;

  function element(tag, name, text) {
    const node = document.createElement(tag);
    node.className = name;
    if (text != null) node.textContent = text;
    return node;
  }

  function parse({ patch = "", status, binary, split, truncated }) {
    const rows = [], hunks = [];
    let left = 0, right = 0, oldMode, newMode;
    let removed = [], added = [];
    if (binary || /^Binary files .* differ$|^GIT binary patch$/m.test(patch)) {
      return { rows, hunks, message: "二进制文件，无法显示文本差异" };
    }
    function flush() {
      for (let i = 0; i < Math.min(removed.length, added.length); i++) {
        highlightChange(removed[i], added[i]);
      }
      if (split) {
        for (let i = 0; i < Math.max(removed.length, added.length); i++) rows.push([removed[i], added[i]]);
      } else {
        for (const cell of removed) rows.push([cell]);
        for (const cell of added) rows.push([cell]);
      }
      removed = [];
      added = [];
    }
    for (const line of patch.split("\n")) {
      const match = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(line);
      if (match) {
        flush();
        left = Number(match[1]);
        right = Number(match[2]);
        hunks.push(rows.length);
        rows.push({ range: match[0], text: line.slice(match[0].length).trim() });
      } else if (!hunks.length) {
        if (line.startsWith("old mode ")) oldMode = line.slice(9);
        if (line.startsWith("new mode ")) newMode = line.slice(9);
      } else if (line) {
        const sign = line[0];
        if (sign === "\\") {
          const prior = added.at(-1) || removed.at(-1) || rows.at(-1)[0];
          if (prior) prior.noNewline = true;
          continue;
        }
        const cell = { sign, text: line.slice(1).replace(/\r$/, "") };
        if (sign !== "+") cell.left = left++;
        if (sign !== "-") cell.right = right++;
        if (sign === "-") removed.push(cell);
        else if (sign === "+") added.push(cell);
        else if (sign === " ") {
          if (removed.length || added.length) flush();
          rows.push(split ? [cell, cell] : [cell]);
        }
      }
    }
    flush();
    if (truncated) rows.push({ notice: "差异较大，仅显示部分内容" });
    const message = oldMode && newMode ? "文件权限变更  " + oldMode + " → " + newMode :
      ({ R: "文件已重命名，内容未变", A: "新增空文件", "?": "新增空文件", D: "空文件已删除",
         T: "文件类型已变更", U: "文件存在合并冲突" })[status] || "没有可显示的文本差异";
    return { rows, hunks, message, digits: String(Math.max(left, right)).length };
  }

  function highlightChange(before, after) {
    const a = before.text, b = after.text;
    const end = Math.min(a.length, b.length);
    let prefix = 0, suffix = 0;
    while (prefix < end && a[prefix] === b[prefix]) prefix++;
    while (prefix + suffix < end && a[a.length - 1 - suffix] === b[b.length - 1 - suffix]) suffix++;
    if (!prefix && !suffix) return;
    if (/[\uDC00-\uDFFF]/.test(a[prefix])) prefix--;
    if (/[\uDC00-\uDFFF]/.test(a[a.length - suffix])) suffix--;
    before.change = [prefix, a.length - suffix];
    after.change = [prefix, b.length - suffix];
  }

  const tokens = /\/\/.*|\/\*.*?(?:\*\/|$)|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\x60(?:\\.|[^\x60\\])*\x60|[a-zA-Z_$][\w$]*|\b(?:0x[\da-f]+|\d+(?:\.\d+)?)(?:[eE][-+]?\d+)?\b/gi;
  const keywords = new Set(("as async await break case catch chan class const continue default defer do else enum export extends " +
    "finally for foreach from func function get go if implements import in interface internal is let map namespace new of override " +
    "package private protected public range readonly record ref return select set static struct switch throw try type typeof " +
    "using var void while yield").split(" "));
  function syntax(token, next) {
    if (token[0] === "/") return "dv-comment";
    if (/^["'\x60]/.test(token)) return next === ":" ? "dv-key" : "dv-string";
    if (/^\d|^(true|false|nil|null|undefined)$/.test(token)) return "dv-value";
    if (keywords.has(token)) return "dv-keyword";
    if (next === "(") return "dv-fn";
    return /^[A-Z]/.test(token) ? "dv-type" : "";
  }

  function paint(cell) {
    const code = element("span", "dv-text");
    const text = cell.text, change = cell.change;
    // 压成单行的构建产物可能命中数十万次，按当前匹配分段高亮。
    const active = view.index - cell.first;
    const first = active > 0 && active < cell.matches?.length ? cell.first + active - active % 256 : cell.first;
    let pos = 0, hit = first;
    // 拆分文本节点，使跨多个语法片段的搜索结果始终只有一个编号。
    function write(end, color) {
      while (pos < end) {
        let stop = end, name = color;
        if (change) {
          if (pos < change[0]) stop = Math.min(stop, change[0]);
          else if (pos < change[1]) { stop = Math.min(stop, change[1]); name += " dv-changed"; }
        }
        const match = hit < first + 256 ? cell.matches?.[hit - cell.first] : undefined;
        const marked = pos >= match;
        if (marked) {
          stop = Math.min(stop, match + view.term.length);
          name += " dv-hit" + (hit === view.index ? " dv-current" : "");
        } else if (match != null) stop = Math.min(stop, match);
        const part = text.slice(pos, stop);
        if (name) {
          const span = element("span", name, part);
          if (marked) span.dataset.hit = hit;
          code.append(span);
        } else code.append(part);
        if (marked && stop === match + view.term.length) hit++;
        pos = stop;
      }
    }
    if (view.color && text.length < 4000) {
      for (const token of text.matchAll(tokens)) {
        const end = token.index + token[0].length;
        const color = syntax(token[0], text[end]);
        if (!color) continue;
        write(token.index, "");
        write(end, color);
        if (color === "dv-comment") break;
      }
    }
    write(text.length, "");
    if (cell.noNewline) code.append(element("span", "dv-eof", "末尾无换行"));
    return code;
  }

  function side(cell, column) {
    if (!cell) return element("div", "dv-side dv-gap");
    const kind = cell.sign === "+" ? "dv-add" : cell.sign === "-" ? "dv-del" : "";
    const node = element("div", "dv-side " + kind);
    if (!view.split || column === 0) node.append(element("span", "dv-number", cell.left));
    if (!view.split || column === 1) node.append(element("span", "dv-number", cell.right));
    const box = element("div", "dv-code");
    box.append(paint(cell));
    node.append(element("span", "dv-sign", cell.sign), box);
    return node;
  }

  function makeRow(row) {
    if (row.notice) return element("div", "dv-notice", row.notice);
    if (row.range) {
      const head = element("div", "dv-hunk");
      head.append(element("span", "dv-range", row.range), element("span", "dv-context", row.text));
      return head;
    }
    const line = element("div", "dv-row");
    line.append(...row.map(side));
    return line;
  }

  function resize() {
    if (!view || view.wrap) return;
    const width = (view.codeWidth + view.gutter) * (view.split ? 2 : 1);
    view.sheet.style.setProperty("--dv-extra", Math.ceil(Math.max(0, width - root.clientWidth)) + "px");
  }

  function mount(page) {
    if (page.childElementCount) return;
    const start = Number(page.dataset.start);
    page.style.height = "";
    page.append(...view.rows.slice(start, start + pageSize).map(makeRow));
    if (view.wrap) return;
    const code = page.querySelector(".dv-code");
    if (!code) return;
    view.gutter = code.parentNode.offsetWidth - code.offsetWidth + 20;
    for (const text of page.getElementsByClassName("dv-text")) view.codeWidth = Math.max(view.codeWidth, text.offsetWidth);
    resize();
  }

  function observe(pages) {
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        const page = entry.target;
        if (!page.isConnected) continue;
        if (entry.isIntersecting) mount(page);
        else if (page.childElementCount && entry.boundingClientRect.height) {
          page.style.height = entry.boundingClientRect.height + "px";
          page.replaceChildren();
        }
      }
    }, { root, rootMargin: "500px 0px" });
    for (const page of pages) observer.observe(page);
    return observer;
  }

  function clear() {
    view?.observer?.disconnect();
    view = null;
    root.replaceChildren();
  }

  function render(options) {
    clear();
    const data = parse(options);
    if (!data.rows.length) {
      root.append(element("div", "dv-empty", data.message));
      return;
    }
    const sheet = element("div", "dv-sheet" + (options.split ? " dv-split" : "") + (options.wrap ? " dv-wrap" : ""));
    sheet.style.setProperty("--dv-digits", Math.max(3, data.digits) + "ch");
    const body = element("div", "dv-body");
    const pages = [];
    for (let i = 0; i < data.rows.length; i += pageSize) {
      const page = element("div", "dv-page");
      page.dataset.start = i;
      const height = data.rows.slice(i, i + pageSize).reduce((h, row) => h + (row.range ? 32 : 22), 0);
      page.style.height = height + "px";
      pages.push(page);
    }
    body.append(...pages);
    sheet.append(body);
    root.append(sheet);
    root.scrollTo(0, 0);
    view = { ...data, sheet, pages, term: "", hits: [], index: 0, codeWidth: 0, gutter: 0, hunk: -1,
      split: options.split, wrap: options.wrap, color: /\.(?:[cm]?[jt]sx?|go|cs|java|jsonc?|rs|c|cpp|h|kt|swift|css|scss)$/i.test(options.path) };
    mount(pages[0]);
    view.observer = observe(pages);
  }

  function reveal(index) {
    const page = view.pages[Math.floor(index / pageSize)];
    mount(page);
    return page.children[index % pageSize];
  }

  function hunk(direction) {
    if (!view?.hunks.length) return;
    root.querySelector(".dv-selected")?.classList.remove("dv-selected");
    const top = root.getBoundingClientRect().top;
    const hunks = view.hunks;
    if (view.lastJump === root.scrollTop) {
      view.hunk = (view.hunk + direction + hunks.length) % hunks.length;
    } else {
      const page = view.pages.findLast(p => p.getBoundingClientRect().top <= top + 1) || view.pages[0];
      mount(page);
      const line = Number(page.dataset.start) + [...page.children].findLastIndex(r => r.getBoundingClientRect().top <= top + 1);
      view.hunk = direction > 0 ? hunks.findIndex(i => i > line) : hunks.findLastIndex(i => i < line);
      if (view.hunk < 0) view.hunk = direction > 0 ? 0 : hunks.length - 1;
    }
    const row = reveal(view.hunks[view.hunk]);
    row.classList.add("dv-selected");
    root.scrollTop += row.getBoundingClientRect().top - top;
    view.lastJump = root.scrollTop;
  }

  function find(query) {
    if (!view) return { index: 0, count: 0 };
    const term = query.toLowerCase();
    if (term === view.term) return { index: view.index, count: view.hits.length };
    view.term = term;
    view.index = 0;
    view.hits = [];
    for (const [i, row] of view.rows.entries()) {
      if (!Array.isArray(row)) continue;
      let changed = false;
      row.forEach((cell, column) => {
        if (!cell || (column && cell === row[0])) return;
        if (cell.matches) changed = true;
        cell.matches = null;
        if (!term) return;
        const code = cell.text.toLowerCase();
        for (let pos = code.indexOf(term); pos !== -1; pos = code.indexOf(term, pos + term.length)) {
          if (!cell.matches) { changed = true; cell.matches = []; cell.first = view.hits.length + 1; }
          cell.matches.push(pos);
          view.hits.push(i);
        }
      });
      if (changed) {
        const shown = view.pages[Math.floor(i / pageSize)].children[i % pageSize];
        if (shown) shown.replaceWith(makeRow(row));
      }
    }
    return step(1);
  }

  function step(direction) {
    const count = view?.hits.length || 0;
    if (!count) return { index: 0, count };
    for (const old of root.querySelectorAll(".dv-current")) old.classList.remove("dv-current");
    const index = view.index = (view.index - 1 + direction + count) % count + 1;
    const line = view.hits[index - 1];
    const row = reveal(line);
    const selector = '[data-hit="' + index + '"]';
    if (!row.querySelector(selector)) row.replaceWith(makeRow(view.rows[line]));
    const matches = reveal(line).querySelectorAll(selector);
    for (const node of matches) node.classList.add("dv-current");
    const mark = matches[0];
    if (mark) {
      const rect = mark.getBoundingClientRect();
      root.scrollTop += rect.top - root.getBoundingClientRect().top - root.clientHeight / 2 + 11;
      if (!view.wrap) {
        const box = mark.closest(".dv-code").getBoundingClientRect();
        if (rect.left < box.left || rect.right > box.right) root.scrollLeft += rect.left - box.left - box.width / 4;
      }
    }
    return { index, count };
  }

  root.addEventListener("scroll", () => {
    if (view && !view.wrap && root.scrollLeft !== view.x) {
      view.x = root.scrollLeft;
      view.sheet.style.setProperty("--dv-x", -view.x + "px");
    }
  });
  new ResizeObserver(resize).observe(root);
  return { render, clear, find, step, hunk };
})();
