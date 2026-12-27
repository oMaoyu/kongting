"use strict";

const workPanel = (() => {
  const panel = $("#workPanel"), rows = $("#workList"), empty = $("#workEmpty");
  const refresh = $("#workRefresh"), bell = $("#workNotices"), tabs = [...panel.querySelectorAll("[data-work]")];
  const states = {
    waiting: ["待回答", "question"], running: ["运行中", "running"],
    permission: ["权限申请", "permission"],
    unknown: ["状态未知", "recent"], completed: ["已完成", "check"],
    interrupted: ["已中断", "recent"], failed: ["未成功", "x"]
  };
  let items = [], tab = "all", timer, notice = "";

  function update() {
    clearTimeout(timer);
    refresh.disabled = true;
    send("activity", { request: ++request });
  }

  function show() {
    main.hidden = $("body > footer").hidden = true;
    panel.hidden = false;
    query.placeholder = "Codex 工作状态 · 筛选项目或会话";
    query.focus();
    tab = "all";
    notice = "正在读取工作状态…";
    $("#workTime").textContent = "";
    filter();
    update();
  }

  function hide() {
    clearTimeout(timer);
    panel.hidden = true;
    items = [];
    rows.replaceChildren();
  }

  function receive(data) {
    refresh.disabled = false;
    setNotices(data.notices);
    items = data.items || [];
    notice = data.notice;
    $("#workTime").textContent = notice ? "稍后自动重试" :
      "更新于 " + new Date().toLocaleTimeString("zh-CN", {hour12: false});
    render();
    timer = setTimeout(update, 3000);
  }

  function ago(unix) {
    const seconds = Math.floor(Date.now() / 1000 - unix);
    if (seconds < 60) return "刚刚";
    if (seconds < 3600) return Math.floor(seconds / 60) + " 分钟前";
    if (seconds < 86400) return Math.floor(seconds / 3600) + " 小时前";
    return new Date(unix * 1000).toLocaleDateString("zh-CN", {month:"short", day:"numeric"});
  }

  function build(item) {
    const row = $("#workTemplate").content.firstElementChild.cloneNode(true);
    row.dataset.id = item.id;
    const open = row.querySelector(".workThread");
    open.onclick = () => send("workThread", { id:item.id });
    const folder = row.querySelector(".workFolder");
    folder.title = "打开目录 · " + item.folder;
    folder.onclick = () => send("workFolder", { id:item.id });
    row.querySelector(".workReview").hidden = !reviewEnabled;
    for (const [action,title] of Object.entries({
      workProject:reviewEnabled ? "打开编辑器、当前 Codex 会话和 Git 审阅" : "打开编辑器和当前 Codex 会话",
      workReview:"查看当前工作区和本轮同期提交",
      workSave:"记住该项目的开发窗口大小和位置"
    })) {
      const button = row.querySelector("." + action);
      button.title = title;
      button.onclick = () => send(action, {id:item.id});
    }
    return row;
  }

  function fill(row, item) {
    const kind = item.approval ? "permission" : item.state;
    const [label, icon] = states[kind] || states.unknown;
    if (row.dataset.kind !== kind) {
      row.dataset.kind = kind;
      row.dataset.state = item.state;
      row.querySelector(".art").replaceChildren(glyph(icon));
      row.querySelector(".workState").textContent = label;
    }
    row.querySelector(".name").textContent = item.project || "本机会话";
    row.querySelector(".detail").textContent = item.name || item.folder;
    row.querySelector(".workThread").title = "在 Codex 打开 · " + (item.name || item.project);
    row.querySelector(".workReview").title = ["running","waiting","unknown"].includes(item.state)
      ? "查看当前工作区" : "查看本轮同期提交和当前工作区";
    const time = row.querySelector("time");
    time.textContent = ago(item.updated);
    time.title = "最近更新 · " + new Date(item.updated * 1000).toLocaleString("zh-CN");
  }

  function render() {
    const term = query.value.trim().toLocaleLowerCase();
    const matches = items.filter(item => !term ||
      (item.folder + " " + item.name).toLocaleLowerCase().includes(term));
    for (const button of tabs) {
      const state = button.dataset.work;
      button.setAttribute("aria-pressed", state === tab);
      const count = button.querySelector("b");
      if (count) count.textContent = matches.filter(item => item.state === state).length;
    }
    const shown = matches.filter(item => tab === "all" || tab === item.state ||
      (tab === "recent" && !["waiting", "running"].includes(item.state)));
    const existing = new Map([...rows.children].map(row => [row.dataset.id, row]));
    shown.forEach((item, index) => {
      const row = existing.get(item.id) || build(item);
      existing.delete(item.id);
      fill(row, item);
      if (rows.children[index] !== row) rows.insertBefore(row, rows.children[index] || null);
    });
    for (const row of existing.values()) row.remove();
    empty.hidden = !!shown.length;
    rows.hidden = !shown.length;
    empty.textContent = notice || (term ? "没有匹配的会话" : tab === "waiting" ? "暂无待确认事项" :
      tab === "running" ? "当前没有运行中的会话" : "暂无会话记录");
  }

  function filter() {
    render();
    rows.scrollTop = 0;
  }

  function keydown(event) {
    if (!rows.children.length) return;
    if (event.key === "Enter" && event.target === query) {
      rows.firstElementChild.querySelector(event.ctrlKey ? ".workFolder" : ".workThread").click();
      return;
    }
    if (!["ArrowDown", "ArrowUp"].includes(event.key)) return;
    event.preventDefault();
    const current = document.activeElement.closest(".workRow");
    const next = event.key === "ArrowDown" ? current?.nextElementSibling || rows.firstElementChild :
      current?.previousElementSibling || rows.lastElementChild;
    next.querySelector(".workThread").focus();
  }

  for (const button of tabs) button.onclick = () => { tab = button.dataset.work; filter(); };
  refresh.onclick = update;
  function setNotices(enabled) {
    bell.setAttribute("aria-pressed", String(enabled));
    bell.title = enabled ? "关闭桌面提醒" : "开启桌面提醒";
  }
  bell.onclick = () => send("workNotices", { enabled: bell.getAttribute("aria-pressed") !== "true" });
  return { show, hide, receive, setNotices, filter, keydown };
})();
