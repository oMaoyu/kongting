"use strict";

const workbench = (() => {
  const panel = $("#deskPanel"), items = $("#deskList"), detail = $("#deskDetail");
  const dialog = $("#aliasDialog"), key = $("#aliasKey");
  let projects = [], visible = [], current = null, preferred = null, ticket = 0, timer, peeked;
  let aliasList = false, savedTimer;
  const date = new Intl.DateTimeFormat("zh-CN",{month:"numeric",day:"numeric",hour:"2-digit",minute:"2-digit",hour12:false});
  function el(tag,text,cls) {
    const node = document.createElement(tag);
    node.textContent = text;
    if (cls) node.className = cls;
    return node;
  }
  function resume(name) {
    for (const id of ["deskContinue","sceneResume"]) {
      const button = $("#" + id);
      button.hidden = !name;
      button.querySelector("span").textContent = name || "";
      button.title = name ? "恢复上次现场 · " + name : "";
    }
  }
  function hide() {
    clearPeek();
    clearTimeout(savedTimer);
    panel.hidden = true;
    items.replaceChildren();
    $("#deskThreads").replaceChildren();
    projects = visible = [];
    current = preferred = null;
    if (dialog.open) dialog.close();
    $("#aliasEntries").replaceChildren();
    presetList.replaceChildren();
    links = [];
  }
  function show(path) {
    main.hidden = $("body > footer").hidden = true;
    panel.hidden = false;
    query.placeholder = "查找项目、工作区或目录";
    query.focus();
    preferred = path;
    resume(null);
    $("#deskEmpty").hidden = detail.hidden = true;
    $("#deskNotice").textContent = "";
    $("#deskCount").textContent = "正在读取项目…";
    send("deskList");
  }
  function filter() {
    const term = query.value.trim().toLowerCase();
    const alt = term.replace(/服务端|服务器/g,"server").replace(/客户端/g,"client");
    visible = projects.filter(p => {
      const all = [p.alias,p.name,p.path,p.folder].join(" ").toLowerCase();
      return all.includes(term) || all.includes(alt);
    });
    items.replaceChildren(...visible.map(p => {
      const row = el("button","");
      row.title = p.path;
      const label = el("strong",p.name);
      row.append(label,el("small",p.opened ? date.format(new Date(p.opened*1000)) :
        p.workspace ? "VS Code 工作区" : p.path.split("\\").slice(-3,-1).join(" / ") || p.path));
      if (p.alias) row.append(el("kbd",p.alias));
      row.onclick = () => { select(p); query.focus(); };
      row.ondblclick = () => run("deskCode");
      return row;
    }));
    $("#deskCount").textContent = visible.length + " 个项目";
    $("#deskEmpty").hidden = !!visible.length;
    $("#deskEmpty").textContent = projects.length ? "没有匹配的项目" : "用搜索找到项目文件夹，选择在编辑器中打开。";
    const choice = preferred || current?.path;
    preferred = null;
    select(visible.find(p => p.path === choice) || visible[0]);
  }
  function run(action) {
    if (current) send(action, {path:current.path});
  }
  function clearPeek() {
    clearTimeout(timer);
    if (peeked?.node.isConnected) peeked.node.textContent = peeked.original;
    peeked = null;
    ticket++;
  }
  function read(path) {
    const request = ++ticket;
    timer = setTimeout(() => send("deskInfo",{path,request}),135);
  }
  function peek(row) {
    clearPeek();
    if (privateView || mode !== "search" || !["project","workspace","editor","deskProject"].includes(row.dataset.kind)) return;
    const node = row.querySelector(".detail");
    peeked = {node,original:node.textContent};
    read(row.title);
  }
  function select(p) {
    clearPeek();
    current = p;
    detail.hidden = !p;
    if (!p) return;
    const active = items.children[visible.indexOf(p)];
    items.querySelector('[aria-current="true"]')?.removeAttribute("aria-current");
    active.setAttribute("aria-current","true");
    active.scrollIntoView({block:"nearest"});
    $("#deskDetail strong").textContent = p.name;
    $("#deskPath").title = p.path;
    $("#deskPath").textContent = p.workspace && p.folder ? "工作区 · " + p.folder : p.path;
    $("#deskAlias span").textContent = p.alias || "别名";
    $("#deskNotice").textContent = "";
    $("#deskThreads").replaceChildren();
    $("#deskActivity span").textContent = "读取中…";
    $("#deskCodex").hidden = $('[data-mode="activity"]').hidden;
    $("#deskDev").hidden = $("#deskCodex").hidden && !p.repo;
    $("#deskRepo").hidden = !reviewEnabled;
    $("#deskReview").disabled = !p.repo;
    $("#deskReview b").textContent = p.repo ? "正在读取分支…" : "未关联 Git 仓库";
    $("#deskReview span").textContent = "";
    $("#deskRepoPath").textContent = "";
    detail.scrollTop = 0;
    read(p.path);
  }
  function status(msg) {
    if (msg.request !== ticket) return;
    const git = msg.type === "deskGit", summary = msg.git?.status;
    const branch = summary?.branch || "分离的 HEAD";
    const changes = summary?.changes ? summary.changes + " 项改动" : "无改动";
    const tasks = [msg.waiting && msg.waiting + " 待确认",msg.running && msg.running + " 运行中"].filter(Boolean).join(" · ");
    if (mode === "search" && peeked) {
      if (git && summary) peeked.git = (msg.git.ignored ? "上级仓库 " : "") + branch + " · " + changes;
      if (!git && msg.available) peeked.tasks = tasks;
      peeked.node.textContent = [peeked.git,peeked.tasks,peeked.original].filter(Boolean).join("   ·   ");
      return;
    }
    if (mode !== "desk" || current?.path !== msg.path) return;
    if (git) {
      if (!current.repo) return;
      $("#deskReview b").textContent = summary ? branch : "无法读取 Git 状态";
      $("#deskReview span").textContent = summary ? changes : "审阅";
      $("#deskReview").title = current.repo;
      if (current.folder !== current.repo) {
        $("#deskRepoPath").textContent = "上级仓库 " + current.repo + (msg.git?.ignored ? " · 当前目录被忽略" : "");
        $("#deskRepoPath").title = $("#deskRepoPath").textContent;
      }
      return;
    }
    $("#deskActivity span").textContent = !msg.available ? "暂时无法读取" :
      tasks || (msg.threads.length ? "最近会话" : "暂无会话");
    const states = {waiting:"待确认",running:"运行中",completed:"已完成",failed:"失败",interrupted:"已中断",unknown:"未知"};
    $("#deskThreads").replaceChildren(...msg.threads.map(t => {
      const row = el("button","");
      row.dataset.state = t.state;
      row.title = t.name + " · " + date.format(new Date(t.updated*1000));
      row.append(el("span",t.name),el("small",states[t.state] || "最近"));
      row.onclick = () => send("workThread",{id:t.id});
      return row;
    }));
  }
  function receive(msg) {
    if (msg.type.startsWith("alias")) { aliases(msg); return; }
    if (msg.type === "deskGit" || msg.type === "deskWork") { status(msg); return; }
    if (mode !== "desk") return;
    if ("remember" in msg) $("#deskTrack").setAttribute("aria-pressed", msg.remember);
    if ("resume" in msg) resume(msg.resume);
    if (msg.type === "deskList") { projects = msg.items; filter(); }
    if (msg.type === "deskSaved") {
      $("#deskNotice").textContent = msg.count ? "已记住 " + msg.count + " 个窗口" : "请先打开项目窗口";
      clearTimeout(savedTimer);
      savedTimer = setTimeout(() => $("#deskNotice").textContent = "",2500);
    }
  }
  const presetFilter = $("#presetFilter"), presetList = $("#presetList");
  let presets = [], links = [];

  function showPresets(active) {
    $("#myTab").setAttribute("aria-pressed", !active);
    $("#presetTab").setAttribute("aria-pressed", active);
    $("#aliasEntries").hidden = active;
    $("#presetPanel").hidden = !active;
    $("#presetError").textContent = "";
    if (active) {
      presetFilter.value = "";
      renderPresets();
      presetFilter.focus();
    } else {
      const entries = links.filter(a => !a.disabled).map(a => {
        const btn = el("button","");
        btn.title = a.path || a.name;
        btn.append(el("kbd",a.key),el("span",a.name),glyph("alias"));
        btn.onclick = () => send("aliasExisting",{key:a.key});
        return btn;
      });
      $("#aliasEntries").replaceChildren(...entries);
      const builtIn = el("div","","builtInSearch");
      builtIn.append(el("kbd","ss"),el("span","默认浏览器搜索"));
      $("#aliasEntries").prepend(builtIn);
    }
  }
  function binding(p) {
    return links.find(a => a.kind === "web" && a.path.toLowerCase() === p.url.toLowerCase());
  }
  function syncRow(row, p) {
    const link = binding(p);
    row.querySelector("input").value = link?.key || p.key;
    row.querySelector("button").setAttribute("aria-checked", !!link && !link.disabled);
  }
  function renderPresets() {
    const term = presetFilter.value.trim().toLowerCase().replace(/\s/g,"");
    presetList.replaceChildren();
    let group;
    for (const p of presets) {
      if (term && ![p.name,p.pinyin,p.key,binding(p)?.key].some(s => s?.toLowerCase().replace(/\s/g,"").includes(term))) continue;
      if (group !== p.group) presetList.append(el("h3",group = p.group));
      const row = el("div","","presetRow");
      row.dataset.key = p.key;
      const label = el("label",p.name), input = el("input",""), toggle = el("button","");
      label.htmlFor = input.id = "preset-" + p.key;
      label.title = p.url;
      input.maxLength = 20;
      input.spellcheck = false;
      input.autocomplete = "off";
      toggle.setAttribute("role","switch");
      toggle.setAttribute("aria-label",p.name);
      row.append(label,input,toggle);
      syncRow(row,p);
      const enabled = () => toggle.getAttribute("aria-checked") === "true";
      const save = on => {
        $("#presetError").textContent = "";
        send("aliasPreset",{preset:p.key,key:input.value,enabled:on});
      };
      input.onfocus = () => input.select();
      input.onkeydown = e => {
        if (e.isComposing) return;
        if (e.key === "Enter") { e.preventDefault(); input.blur(); }
        if (e.key === "Escape") { e.preventDefault(); syncRow(row,p); input.blur(); }
      };
      input.onchange = () => save(enabled());
      toggle.onclick = () => save(!enabled());
      presetList.append(row);
    }
    if (!group) presetList.textContent = "没有匹配的网站";
    presetList.scrollTop = 0;
  }
  presetFilter.oninput = renderPresets;
  $("#myTab").onclick = () => showPresets(false);
  $("#presetTab").onclick = () => showPresets(true);

  function aliases(msg) {
    if (msg.type === "aliasPresetSaved" || msg.type === "aliasPresetError") {
      if (msg.items) {
        links = msg.items;
        if (mode === "search") fetchRows(false,0,true);
        if (!$("#aliasEntries").hidden) showPresets(false);
      }
      const row = presetList.querySelector('[data-key="' + msg.preset + '"]');
      if (row) {
        syncRow(row,presets.find(p => p.key === msg.preset));
        $("#presetError").textContent = msg.message || "";
      }
      return;
    }
    if (msg.type === "aliasChanged") {
      dialog.close();
      if (mode === "desk") send("deskList");
      if (mode === "search") fetchRows(false,0,true);
      if (aliasList) send("aliasList");
      return;
    }
    if (msg.type === "aliasError") { $("#aliasError").textContent = msg.message; key.focus(); return; }
    const all = msg.type === "aliasList";
    if (!dialog.open) aliasList = all;
    $("#aliasSite").hidden = !all;
    $("#aliasTabs").hidden = !all;
    $("#aliasEntries").hidden = !all;
    $("#presetPanel").hidden = true;
    $("#aliasForm").hidden = all;
    if (all) {
      presets = msg.presets;
      links = msg.items;
      showPresets(false);
    } else {
      $("#aliasUrl").hidden = msg.template == null;
      $("#aliasUrl").value = msg.template || "";
      $("#aliasName").textContent = msg.template == null ? msg.name : "网站搜索 · 用 {q} 代表关键词";
      $("#aliasRemove").hidden = !msg.key;
      $("#aliasError").textContent = "";
      key.value = msg.key;
    }
    if (!dialog.open) dialog.showModal();
    if (!all) { key.focus(); key.select(); }
  }
  function keydown(event) {
    if (!visible.length || event.target.closest("button")) return;
    if (event.key === "ArrowUp" || event.key === "ArrowDown") {
      event.preventDefault();
      const delta = event.key === "ArrowDown" ? 1 : -1;
      select(visible[(visible.indexOf(current) + delta + visible.length) % visible.length]);
    }
    if (event.repeat) return;
    if (event.key === "F2") { event.preventDefault(); run("aliasProject"); }
    if (event.key === "Enter") { event.preventDefault(); run(event.ctrlKey ? "deskDev" : "deskCode"); }
  }
  $("#deskAlias").onclick = () => run("aliasProject");
  $("#deskAliases").onclick = () => send("aliasList");
  $("#aliasSite").onclick = () => send("aliasSite");
  $("#aliasClose").onclick = () => dialog.close();
  $("#aliasBack").onclick = () => aliasList ? send("aliasList") : dialog.close();
  $("#aliasForm").onsubmit = e => {
    e.preventDefault();
    if (!key.value.trim()) { $("#aliasError").textContent = "请输入别名"; return; }
    send("aliasSave",{key:key.value,template:$("#aliasUrl").value});
  };
  $("#aliasRemove").onclick = () => send("aliasSave",{key:""});
  dialog.onclose = () => { if (mode === "desk" || mode === "search") query.focus(); };
  $("#deskTrack").onclick = () => send("deskRemember",{enabled:$("#deskTrack").getAttribute("aria-pressed") !== "true"});
  $("#deskRefresh").onclick = () => send("deskList");
  $("#sceneResume").onclick = $("#deskContinue").onclick = () => send("deskResume");
  for (const id of ["deskCode","deskDev","deskReview","deskSave","deskFolder"]) $("#" + id).onclick = () => run(id);
  return {show,hide,filter,receive,resume,keydown,peek,clearPeek,editor:s => $("#deskCode span").textContent = s};
})();
