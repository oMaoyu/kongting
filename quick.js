"use strict";

const $ = selector => document.querySelector(selector);
const bridge = window.chrome.webview;
const send = (type, fields) => bridge.postMessage({ type, ...fields });
const query = $("#query"), main = $("main"), list = $("#list"), confirmClear = $("#clearDialog");
const modes = document.querySelectorAll("[data-mode]");
const kinds = { text: "文本", image: "图片", files: "文件" };
let mode, favorites, request = 0, offset = 0, selected = -1, delay, errorTimer;
let openRequest = null, searchText = "", latinCommit = false;
let selectionKey, privacyKey, reviewEnabled;
let restoreRow = null, privateView = false, readingContent = false;
let count = 0, loading = false;
let firstBatch = -1;
const previewPanel = $("#previewPanel");
const canPreview = kind => ["file", "folder", "project"].includes(kind);

function closePreview() {
  previewPanel.hidden = $("#previewHint").hidden = true;
  $("#previewText").textContent = "";
  $("#previewPicture").removeAttribute("src");
  main.hidden = false;
}

function previewRow(index) {
  const row = list.children[index];
  if (!row || !canPreview(row.dataset.kind)) return;
  select(index);
  main.hidden = true;
  previewPanel.hidden = false;
  $("#previewHead .name").textContent = row.querySelector(".name").textContent;
  $("#previewHead .detail").textContent = row.title;
  $("#previewText").hidden = false;
  $("#previewText").textContent = "正在读取…";
  $("#previewPicture").hidden = true;
  $("#previewHint").hidden = true;
  send("preview", {id:Number(row.dataset.id), request});
}

$("#previewHint").onclick = () => previewRow(selected);
$("#backToResults").onclick = () => { closePreview(); select(selected); query.focus(); };
$("#openPreview").onclick = () => list.children[selected]?.click();
$("#saveLayout").onclick = () => send("saveLayout");
for (const button of document.querySelectorAll("[data-scene]"))
  button.onclick = () => send("scene", {name:button.dataset.scene, theme:$("#restTheme").value});

function reset() {
  clearTimeout(delay);
  closePreview();
  $("#scenesPanel").hidden = true;
  $("body > footer").hidden = false;
  query.readOnly = false;
  notesPanel.hide();
  workPanel.hide();
  utilityPanel.hide();
  workbench.hide();
  readingContent = false;
  request++;
  openRequest = null;
  searchText = "";
  latinCommit = false;
  restoreRow = null;
  selected = -1;
  query.value = "";
  list.replaceChildren();
  $("#empty").hidden = $("#more").hidden = $("#error").hidden = true;
  $("#count").textContent = "";
  if (confirmClear.open) confirmClear.close("cancel");
}

function show(next, saved = false, editPinned = false, project = null) {
  reset();
  mode = privateView && ["clips","notes","activity","desk"].includes(next) ? "tools" : next;
  favorites = saved;
  const clips = mode === "clips";
  for (const button of modes) button.setAttribute("aria-pressed", button.dataset.mode === mode);
  $("#filters").hidden = !clips;
  if (mode === "desk") { workbench.show(project); return; }
  if (mode === "tools") {
    main.hidden = $("body > footer").hidden = true;
    query.readOnly = true;
    utilityPanel.open("home");
    return;
  }
  if (mode === "activity") {
    workPanel.show();
    return;
  }
  if (mode === "scenes") {
    main.hidden = $("body > footer").hidden = true;
    $("#scenesPanel").hidden = false;
    $("#sceneNotice").textContent = "";
    query.value = "工作场景";
    query.readOnly = true;
    $("#restTheme").value = document.body.dataset.theme;
    send("scenes");
    return;
  }
  if (mode === "notes") {
    send("notes");
    notesPanel.show(editPinned);
    return;
  }
  $("#today").setAttribute("aria-pressed", !favorites);
  $("#favorites").setAttribute("aria-pressed", favorites);
  $("#clear").hidden = favorites;
  $("#locateHint").hidden = $("#refresh").hidden = clips;
  $("#action").textContent = clips ? "复制" : "打开";
  query.placeholder = clips ? "搜索剪贴板" : "搜索应用、项目或文件";
  query.focus();
  if (!matchMedia("(prefers-reduced-motion: reduce)").matches)
    main.animate([{opacity:.65,translate:"0 3px"},{opacity:1,translate:"0 0"}],
      {duration:145,easing:"cubic-bezier(.2,.75,.25,1)"});
  if (!clips) renderStatus();
  fetchRows();
}

function fetchRows(append = false, wait = 0, keepSelection = false) {
  clearTimeout(delay);
  workbench.clearPeek();
  restoreRow = keepSelection && selected > 0 ? list.children[selected].title : null;
  offset = append ? list.childElementCount : 0;
  $("#more").hidden = true;
  if (!append) {
    closePreview();
    selected = -1;
    list.replaceChildren();
    $("#empty").hidden = true;
  }
  readingContent = false;
  searchText = query.value.trim();
  if (mode === "search" && ["今天修改的文件","今天修改"].includes(searchText)) $("#count").textContent = "正在检查修改时间…";
  const payload = { request: ++request, query: searchText };
  if (mode === "clips") Object.assign(payload, { favorites, offset });
  delay = setTimeout(() => send(mode, payload), wait);
}

function renderStatus() {
  $("#refresh").disabled = loading;
  $("#count").textContent = (loading ? "正在索引 " : "已索引 ") + count.toLocaleString("zh-CN") + " 项";
}

function handle(message) {
  if (message.type === "hide") { mode = null; reset(); return; }
  if (message.type.startsWith("desk") || message.type.startsWith("alias")) {
    if (mode && !privateView) workbench.receive(message);
    return;
  }
  if (message.request != null && message.request !== request) return;
  if (message.count != null) { count = message.count; loading = message.loading; }
  if (message.type === "show") {
    document.body.dataset.theme = message.theme;
    privateView = !!message.privacyMode;
    selectionKey = message.selectionKey;
    privacyKey = message.privacyKey;
    reviewEnabled = message.git;
    $('[data-mode="activity"]').hidden = !message.codex;
    $('[data-scene="develop"] small').textContent = ["编辑器", message.codex && "Codex", reviewEnabled && "Git 审阅"].filter(Boolean).join("、");
    for (const tab of modes) tab.disabled = privateView && ["clips","notes","activity","desk"].includes(tab.dataset.mode);
    workbench.editor(message.editor);
    if (message.noteKey) $('[data-mode="notes"]').title = "备忘录 · " + message.noteKey;
    show(message.mode, false, message.editPinned, message.project);
    return;
  }
  if (!mode) return;
  switch (message.type) {
    case "toolData":
    case "toolStart":
      if (mode === "tools") utilityPanel.receive(message);
      break;
    case "activity":
      if (mode === "activity") workPanel.receive(message);
      break;
    case "workNotices":
      workPanel.setNotices(message.enabled);
      break;
    case "status":
      if (mode === "search" && !readingContent) {
        renderStatus();
        if (!loading && previewPanel.hidden && !$("#aliasDialog").open) fetchRows(false, 0, true);
      }
      break;
    case "scenes":
      for (const button of document.querySelectorAll("[data-scene]"))
        button.setAttribute("aria-pressed", String(button.dataset.scene === message.current));
      $("#sceneNotice").textContent = message.notice;
      if ("resume" in message) workbench.resume(message.resume);
      break;
    case "thumbnail":
      if (message.preview.image && list.children[message.id]) {
        const thumb = new Image();
        thumb.className = "art";
        thumb.alt = "";
        thumb.src = message.preview.image;
        list.children[message.id].querySelector(".art").replaceWith(thumb);
      }
      break;
    case "preview":
      if (previewPanel.hidden || message.id !== selected) break;
      $("#previewText").hidden = !!message.preview.image;
      $("#previewPicture").hidden = !message.preview.image;
      $("#previewText").textContent = message.preview.text ?? "";
      $("#previewText").scrollTop = 0;
      if (message.preview.image) $("#previewPicture").src = message.preview.image;
      if (message.preview.detail) $("#previewHead .detail").textContent = message.preview.detail;
      break;
    case "results":
      if (firstBatch === request && !message.partial && list.firstElementChild) {
        list.append(...message.items.slice(1).map(makeRow));
        firstBatch = -1;
        if (restoreRow) {
          const index = message.items.findIndex(item => (item.path || item.name) === restoreRow);
          if (index > 0) select(index);
          restoreRow = null;
        }
        return;
      }
      firstBatch = message.partial ? request : -1;
      list.replaceChildren();
      selected = -1;
      $("#empty").hidden = true;
      renderStatus();
      renderRows(message.items);
      if (restoreRow && !message.partial) {
        const index = message.items.findIndex(item => (item.path || item.name) === restoreRow);
        if (index > 0) select(index);
        restoreRow = null;
      }
      if (openRequest) {
        const first = message.items[0];
        if (first && (openRequest === "first" || first.exactShortcut)) list.firstElementChild.click();
        openRequest = null;
      }
      break;
    case "history":
      $("#count").textContent = message.data.total + " 条记录";
      $("#more").hidden = !message.data.more;
      $("#clear").disabled = message.data.total === 0;
      renderRows(message.data.items);
      break;
    case "changed":
      if (mode === "clips") fetchRows();
      break;
    case "error":
      clearTimeout(errorTimer);
      $("#error").textContent = message.message;
      $("#error").hidden = false;
      errorTimer = setTimeout(() => $("#error").hidden = true, 3000);
      break;
  }
}

function glyph(kind) {
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  const use = document.createElementNS(svg.namespaceURI, "use");
  use.setAttribute("href", "#" + kind);
  svg.append(use);
  return svg;
}

function action(item, type, symbol, label) {
  const button = document.createElement("button");
  button.title = label;
  button.setAttribute("aria-label", label);
  button.append(glyph(symbol));
  if (type === "toggle" && item.favorite) button.className = "saved";
  button.onclick = event => { event.stopPropagation(); send(type, { id: item.id }); };
  return button;
}

function makeRow(item) {
  const clip = mode === "clips";
  const row = document.createElement("div");
  row.className = "row";
  row.dataset.id = item.id;
  row.dataset.kind = item.kind;
  if (item.exactShortcut) row.dataset.exact = "true";
  row.title = clip ? item.text : item.kind === "command" ? item.name : item.path || item.name;
  const art = document.createElement(item.thumb ? "img" : "div");
  art.className = "art " + item.kind;
  if (item.thumb) art.src = item.thumb;
  else art.append(glyph(({files:"folder",workspace:"project",deskProject:"desk",editor:"activity",source:"file",content:"search",web:"search",textTool:"text",reminder:"notify"})[item.kind] || item.kind));
  const info = document.createElement("div");
  info.className = "info";
  const name = document.createElement("div"), detail = document.createElement("div");
  name.className = "name";
  detail.className = "detail";
  name.textContent = clip ? item.text : item.name;
  if (clip) {
    const hint = item.kind === "text" && utilityPanel.identify(item.text);
    if (hint?.color) { art.style.background = hint.color; art.replaceChildren(); }
    detail.textContent = (hint?.label || kinds[item.kind]) + " · " + item.time;
  }
  else if (item.kind === "web") detail.textContent = item.path || "输入 " + item.alias + " 空格 关键词";
  else if (item.kind === "deskProject") detail.textContent = "项目工作台  ·  " + item.path;
  else if (item.kind === "editor") detail.textContent = "在编辑器打开  ·  " + item.path;
  else if (item.kind === "workspace") detail.textContent = "打开开发项目  ·  " + item.path;
  else if (item.kind === "source") detail.textContent = "在编辑器定位  ·  " + item.path;
  else if (item.kind === "content") detail.textContent = "回车搜索本机文本和源码  ·  每个文件最多 1 MB";
  else if (item.kind === "reminder") detail.textContent = "回车添加提醒";
  else if (item.kind === "textTool") detail.textContent = "在文本工具中打开";
  else if (item.kind === "calc") detail.textContent = item.path + "  ·  回车复制结果";
  else if (item.kind === "project") detail.textContent = "Git 工作区  ·  " + item.path;
  else if (item.kind === "game") detail.textContent = "Steam 游戏  ·  " + item.path;
  else if (item.kind === "level") detail.textContent = "系统音量";
  else if (item.kind === "command")
    detail.textContent = ["mute", "windows", "taskmgr", "network", "display", "explorer"].includes(item.path) ? "系统操作" : "空庭";
  else detail.textContent = item.kind === "app" ? "应用" : item.path;
  info.append(name, detail);
  row.append(art, info);
  if (!clip && !privateView && ["app","project","deskProject","editor","workspace","folder","file","command"].includes(item.kind)) {
    if (item.alias) {
      const key = document.createElement("kbd");
      key.textContent = item.alias;
      key.className = "aliasBadge";
      row.append(key);
    }
    const edit = action(item,"aliasResult","alias","设置搜索别名 (F2)");
    edit.className = "editAlias";
    row.append(edit);
  }
  if (clip) {
    if (item.kind === "image") row.append(action(item, "pinClip", "pin", "贴到屏幕"));
    else row.append(action(item, "clipTools", "command", "智能操作"));
    row.append(action(item, "toggle", "star", item.favorite ? "取消收藏" : "收藏"),
               action(item, "delete", "trash", "删除"));
  } else if (item.kind === "app") {
    if (item.dockPinned != null) {
      const dock = document.createElement("button");
      dock.className = "dockPin";
      dock.setAttribute("aria-pressed", String(item.dockPinned));
      dock.title = item.dockPinned ? "从底栏取消固定" : "固定到底栏";
      dock.textContent = item.dockPinned ? "已固定到底栏" : "固定到底栏";
      dock.onclick = event => {
        event.stopPropagation();
        send("pinDock", {id:item.id,name:item.name,query:searchText,request:++request});
      };
      row.append(dock);
    }
    const pin = action(item,"pinApp","pin",item.pinned ? "从搜索首页取消固定" : "固定在搜索首页");
    pin.classList.toggle("saved",item.pinned);
    pin.onclick = event => { event.stopPropagation(); send("pinApp",{id:item.id,query:searchText,request:++request}); };
    row.append(pin,action(item,"locate","folder","应用位置 (Ctrl+Enter)"));
  } else if (item.kind === "game") {
    row.append(action(item, "locate", "folder", "打开游戏目录 (Ctrl+Enter)"));
  } else if (canPreview(item.kind)) {
    const preview = action(item, "preview", "preview", "快速预览 (F3)");
    preview.onclick = event => { event.stopPropagation(); previewRow(item.id); };
    if (item.kind !== "project") row.append(action(item,"editFile","activity","在开发编辑器中打开"));
    row.append(preview, action(item, "path", "copy", "复制路径 (Ctrl+C)"),
               action(item, "locate", "folder", "打开所在文件夹 (Ctrl+Enter)"));
  }
  row.onclick = event => {
    if (item.kind === "web" && !item.path) { query.value = item.alias + " "; query.focus(); return; }
    if (event.detail >= 2) return;
    if (item.kind !== "content") { send(clip ? "copy" : "open", { id: item.id }); return; }
    readingContent = true;
    selected = -1;
    list.replaceChildren();
    $("#empty").hidden = false;
    $("#empty").textContent = "正在搜索正文，修改关键词可中止…";
    send("content", {text:item.path, request:++request});
  };
  return row;
}

function renderRows(items) {
  list.append(...items.map(makeRow));
  if (!offset) main.scrollTop = 0;
  if (!list.childElementCount) {
    $("#empty").textContent = mode === "search" && searchText === "最近截图" ? "系统截图目录暂无文件" :
      query.value.trim() ? "没有匹配结果" : mode === "search" ? "暂无应用" : favorites ? "暂无收藏" : "今天还没有记录";
    $("#empty").hidden = false;
  } else if (!offset || selected < 0) select(0);
  else if (items.length) select(offset);
}

function select(index) {
  const rows = list.children;
  rows[selected]?.classList.remove("active");
  selected = index;
  rows[index].classList.add("active");
  const kind = rows[index].dataset.kind;
  workbench.peek(rows[index]);
  $("#locateHint").hidden = !canPreview(kind) && kind !== "app" && kind !== "game";
  $("#previewHint").hidden = !canPreview(kind) || !previewPanel.hidden;
  $("#action").textContent = mode === "clips" || kind === "calc" ? "复制" : kind === "content" ? "搜索" : kind === "reminder" ? "添加" : kind === "command" ? "执行" : kind === "game" ? "启动" : "打开";
  rows[index].scrollIntoView({ block: "nearest" });
}

for (const button of modes) button.onclick = () => show(button.dataset.mode);
$("#today").onclick = () => show("clips");
$("#favorites").onclick = () => show("clips", true);
$("#close").onclick = () => { reset(); send("close"); };
$("#refresh").onclick = () => { send("index"); query.focus(); };
$("#clear").onclick = () => { confirmClear.returnValue = "cancel"; confirmClear.showModal(); };
confirmClear.onclose = () => { if (confirmClear.returnValue === "clear") send("clear"); };
$("#more").onclick = () => { fetchRows(true); query.focus(); };
function updateQuery(event) {
  if (!mode || mode === "tools" || mode === "notes" || mode === "scenes") return;
  if (mode === "activity") { workPanel.filter(); return; }
  if (mode === "desk") { workbench.filter(); return; }
  const value = query.value.trim();
  if (event.type === "compositionend") latinCommit = mode === "search" && /^[a-z0-9][a-z0-9 .+-]*$/i.test(value);
  else if (value !== searchText) latinCommit = false;
  // 确认英文时输入法会重复发送相同文本，保留已经显示或正在查询的结果。
  if (mode === "search" && searchText === value) return;
  openRequest = null;
  if (mode === "search" || !event.isComposing) fetchRows(false, mode === "clips" ? 65 : 8);
}
query.addEventListener("input", updateQuery);
query.addEventListener("compositionend", updateQuery);

// 中文输入法可能只把确认英文的 Enter 以 keyup 交给页面。选汉字或模糊匹配只刷新列表。
query.addEventListener("keyup", event => {
  const confirmed = latinCommit;
  latinCommit = false;
  if (!confirmed || event.isComposing || event.ctrlKey || event.altKey) return;
  if (event.key !== "Enter" && event.code !== "Enter" && event.code !== "NumpadEnter") return;
  const first = list.firstElementChild;
  if (first?.dataset.exact) send("open", { id: Number(first.dataset.id) });
  else if (!first && $("#empty").hidden) openRequest = "exact";
});

document.onkeydown = event => {
  if (event.isComposing || event.keyCode === 229 || event.defaultPrevented || confirmClear.open || $("#aliasDialog").open) return;
  latinCommit = false;
  const key = event.key, rows = list.children;
  if (key === "F3" || (key === "Escape" && !previewPanel.hidden)) {
    event.preventDefault();
    if (previewPanel.hidden) previewRow(selected); else $("#backToResults").click();
    return;
  }
  if (mode === "tools") {
    if (key === "Escape" && !utilityPanel.back()) $("#close").click();
    return;
  }
  if (key === "Escape") { $("#close").click(); return; }
  if (mode === "desk") { workbench.keydown(event); return; }
  if (mode === "activity") { workPanel.keydown(event); return; }
  if (mode === "notes" || mode === "scenes") return;
  if (key === "ArrowUp" || key === "ArrowDown") {
    event.preventDefault();
    query.focus();
    if (!previewPanel.hidden) {
      const step = key === "ArrowDown" ? 1 : -1;
      for (let i=1; i<=rows.length; i++) {
        const next = (selected + step*i + rows.length) % rows.length;
        if (canPreview(rows[next].dataset.kind)) { previewRow(next); break; }
      }
    }
    else if (key === "ArrowDown" && selected === rows.length - 1 && !$("#more").hidden) fetchRows(true);
    else if (rows.length) select((selected + (key === "ArrowDown" ? 1 : -1) + rows.length) % rows.length);
    return;
  }
  if (event.repeat || event.target.closest("button")) return;
  if (key === "F2" && mode === "search" && selected >= 0) {
    event.preventDefault();
    rows[selected].querySelector(".editAlias")?.click();
    return;
  }
  if (readingContent && selected === -1 && key === "Enter") { event.preventDefault(); return; }
  if (selected < 0) {
    if (key === "Enter" && !event.ctrlKey && mode === "search" && query.value.trim() && $("#empty").hidden) {
      event.preventDefault();
      openRequest = "first";
    }
    return;
  }
  if (event.ctrlKey && mode === "search" && !canPreview(rows[selected].dataset.kind)
    && !(["app","game"].includes(rows[selected].dataset.kind) && key === "Enter")) return;
  if (!previewPanel.hidden && event.ctrlKey && key.toLowerCase() === "c" && !getSelection().isCollapsed) return;
  const id = rows[selected].dataset.id;
  if (key === "Enter") {
    event.preventDefault();
    if (mode === "clips") send("copy", { id });
    else if (event.ctrlKey) send("locate", { id: Number(id) });
    else rows[selected].click();
  } else if (event.ctrlKey && key.toLowerCase() === "c" && query.selectionStart === query.selectionEnd) {
    event.preventDefault();
    if (mode === "clips") send("copy", { id });
    else send("path", { id: Number(id) });
  }
};
bridge.addEventListener("message", event => handle(event.data));
