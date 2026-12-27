"use strict";

const $ = s => document.querySelector(s);
const bridge = window.chrome.webview;
const send = (type, data) => bridge.postMessage({type, ...data});
const icon = (node, name) => node.querySelector("use").setAttribute("href", "#" + name);
let volume = null, muted = false;
let lastOrder = [];
let lastApps;
let peekDelay;
let focusTick;

function renderApps(pins, items) {
  const windows = new Map(items.map(item => [item.id, item]));
  const order = lastOrder.filter(id => windows.has(id));
  for (const item of items) if (!order.includes(item.id)) order.push(item.id);
  lastOrder = order;
  const groups = new Map(pins.map(pin => [pin.key, {app:pin, group:[]}]));
  for (const id of order) {
    const item = windows.get(id);
    if (!groups.has(item.key)) groups.set(item.key, {app:item, group:[]});
    groups.get(item.key).group.push(item);
  }
  const apps = [...groups.values()];
  const signature = apps.map(({app,group}) => [app.key,!!app.id,app.name,...group.map(w => [w.id,w.minimized,w.active])].join("/")).join("|");
  if (signature === lastApps) return;
  lastApps = signature;
  clearTimeout(peekDelay);
  const list = $("#apps");
  const scroll = list.scrollLeft;
  list.replaceChildren(...apps.map(({app,group}) => {
    const item = group[0] || app;
    const button = document.createElement("button");
    const img = document.createElement("img");
    img.src = item.icon;
    img.alt = "";
    img.draggable = false;
    button.append(img);
    let label = app.name;
    if (item.key !== "explorer") {
      button.oncontextmenu = event => {
        event.preventDefault();
        clearTimeout(peekDelay);
        send("pinMenu", {key:item.key, id:item.id || ""});
      };
      button.setAttribute("aria-haspopup", "menu");
    }
    if (group.length) {
      const peek = manual => {
        const rect = button.getBoundingClientRect();
        send("peek", {ids:group.map(w => w.id).join(","), manual:String(manual),
          center:String(Math.round((rect.left + rect.width / 2) * devicePixelRatio))});
      };
      button.onpointerenter = () => {
        clearTimeout(peekDelay);
        peekDelay = setTimeout(() => { if (button.matches(":hover")) peek(false); }, 240);
      };
      button.onpointerleave = () => clearTimeout(peekDelay);
      button.classList.add("running");
      button.classList.toggle("active", group.some(w => w.active));
      button.classList.toggle("minimized", group.every(w => w.minimized));
      if (group.length > 1) {
        const badge = document.createElement("sup");
        badge.textContent = group.length;
        label += " · " + group.length + " 个窗口 · 滚轮切换";
        button.append(badge);
        button.onclick = () => { clearTimeout(peekDelay); peek(true); };
        let index = group.findIndex(w => w.active);
        button.onwheel = event => {
          if (!event.deltaY || event.shiftKey) return;
          event.preventDefault();
          event.stopPropagation();
          clearTimeout(peekDelay);
          if (index < 0 && event.deltaY < 0) index = 0;
          index = (index + Math.sign(event.deltaY) + group.length) % group.length;
          send("cycle", {id:group[index].id});
        };
      } else {
        label += item.active ? " · 最小化" : item.minimized ? " · 还原" : " · 切换";
        button.onclick = () => { clearTimeout(peekDelay); send("activate", {id:item.id}); };
      }
    } else button.onclick = () => send("launch", {key:item.key});
    button.ariaLabel = label;
    if (!group.length) button.title = label + (item.key === "explorer" ? "" : " · 右键取消固定");
    return button;
  }));
  list.scrollLeft = scroll;
}

function renderFocus(deadline, paused) {
  clearTimeout(focusTick);
  const button = $("#focus");
  const left = deadline - Date.now();
  const seconds = deadline ? Math.max(0, Math.ceil(left / 1000)) : paused;
  button.hidden = !seconds;
  if (!seconds) return;
  button.title = button.ariaLabel = deadline ? "暂停专注" : "继续专注";
  $("#focusIcon").setAttribute("d", deadline ? "M5 4h5v16H5zM14 4h5v16h-5z" : "M6 3v18l15-9Z");
  $("#focus b").textContent = [Math.floor(seconds / 60), seconds % 60].map(n => String(n).padStart(2, "0")).join(":");
  if (deadline && !document.hidden) focusTick = setTimeout(() => renderFocus(deadline, 0), (left - 1) % 1000 + 9);
}
document.addEventListener("visibilitychange", () => { if (document.hidden) clearTimeout(focusTick); });

const networks = { wifi: "Wi-Fi", wired: "有线", offline: "离线", other: "其他", unknown: "未知" };
const powerStates = { battery: "放电中", charging: "充电中", plugged: "已接电", full: "已充满", unknown: "未知" };

function renderSystem(info, weather) {
  const network = $("#network");
  const type = networks[info.network];
  network.querySelector("b").textContent = type;
  network.title = network.ariaLabel = (info.network === "wired" ? "有线网络" : type) + " · 查看 Wi-Fi 列表";
  icon(network, info.network === "unknown" ? "other" : info.network);
  for (const [id, value] of [["cpu", info.cpu], ["memory", info.memory], ["powerLevel", info.battery]]) {
    const item = $("#" + id);
    item.hidden = value == null && id !== "cpu";
    item.querySelector("b").textContent = value == null ? "—" : value + "%";
  }
  if (!audioSlider.matches(":active")) renderLevel(info.volume, info.muted);
  if (info.battery != null) {
    const power = $("#powerLevel");
    const state = powerStates[info.powerState];
    power.dataset.state = info.powerState;
    $("#powerState").textContent = state;
    const detail = info.powerState === "plugged" ? "已接通电源，未充电" : state;
    power.title = power.ariaLabel = info.battery + "% · " + detail + " · 控制中心";
    power.querySelector("rect").setAttribute("width", info.battery * .15);
  }
  const now = new Date();
  $("time").textContent = now.toTimeString().slice(0,5);
  $("#clock small").textContent = weather || now.toLocaleDateString("zh-CN");
  $("#clock").title = now.toLocaleDateString("zh-CN", { dateStyle: "full" });
}

$("#apps").onwheel = event => { $("#apps").scrollLeft += event.deltaY; };
const trayButton = $("#trayButton"), trayPanel = $("#trayPanel");
const wifiButton = $("#network"), wifiPanel = $("#wifiPanel");
const audioButton = $("#sound"), audioPanel = $("#audioPanel");
const audioSlider = $("#audioSlider"), audioMute = $("#audioMute");
function togglePopup(button, type) {
  const box = button.getBoundingClientRect();
  const left = Math.max(0, Math.min(innerWidth - 320, Math.round(box.left + box.width / 2 - 160)));
  send(type, {left: String(left)});
}
trayButton.onclick = $("#trayClose").onclick = () => togglePopup(trayButton, "tray");
wifiButton.onclick = $("#wifiClose").onclick = () => togglePopup(wifiButton, "wifi");
audioButton.onclick = $("#audioClose").onclick = () => togglePopup(audioButton, "audio");
$("#wifiRefresh").onclick = event => {
  event.currentTarget.disabled = true;
  send("wifiRefresh");
};
function showPopup(button, panel, {type, left, height}) {
  panel.style.left = left + "px";
  panel.style.height = height + "px";
  panel.hidden = false;
  button.setAttribute("aria-expanded", "true");
  // 首帧布局与绘制完成后再让窗口露出面板，底栏始终留在原位。
  requestAnimationFrame(() => requestAnimationFrame(() => {
    if (!panel.hidden) send("popupReady", {panel:type, height:String(height)});
  }));
}
function renderLevel(level, isMuted) {
  volume = level;
  muted = isMuted;
  const percent = volume == null ? "—" : volume + "%";
  const value = muted ? "静音" : percent;
  icon(audioButton, muted || !volume ? "mute" : "volume");
  $("#sound b").textContent = value;
  audioButton.title = audioButton.ariaLabel = "音量与输出设备 · " + value + " · 滚轮调音量";
  audioMute.disabled = audioSlider.disabled = volume == null;
  audioMute.title = muted ? "取消静音" : "静音";
  audioMute.setAttribute("aria-pressed", String(muted));
  icon(audioMute, muted ? "mute" : "volume");
  audioSlider.value = volume ?? 0;
  audioSlider.style.setProperty("--level", audioSlider.value + "%");
  audioSlider.setAttribute("aria-valuetext", percent);
  $("#audioValue").textContent = percent;
}
function showAudio(data) {
  const mixer = data.type === "mixer";
  for (const tab of document.querySelectorAll("[data-audio-tab]"))
    tab.setAttribute("aria-pressed", String(tab.dataset.audioTab === data.type));
  $("#audioList").hidden = mixer;
  $("#mixerList").hidden = !mixer;
  if (mixer) {
    showMixer(data);
    return;
  }
  const list = $("#audioList");
  const opening = audioPanel.hidden;
  const scroll = list.scrollTop;
  const template = $("#audioRow").content.firstElementChild;
  list.replaceChildren(...data.items.map(item => {
    const row = template.cloneNode(true);
    icon(row, item.kind);
    row.title = row.querySelector("span").textContent = item.name;
    row.setAttribute("aria-pressed", String(item.current));
    row.disabled = item.current;
    row.onclick = () => send("audioSelect", {id:item.id});
    return row;
  }));
  if (!data.items.length) list.textContent = data.error || "暂无可用的输出设备";
  showPopup(audioButton, audioPanel, data);
  if (opening) list.querySelector(":disabled")?.scrollIntoView({block:"nearest"});
  else list.scrollTop = scroll;
}
for (const button of document.querySelectorAll("[data-audio-tab]"))
  button.onclick = () => send("audioTab", {tab:button.dataset.audioTab});

function showMixer(data) {
  const list = $("#mixerList");
  const rows = new Map([...list.children].map(row => [row.dataset.id, row]));
  const scroll = list.scrollTop;
  if (!rows.size) list.textContent = "";
  data.items.forEach((item, index) => {
    let row = rows.get(item.id);
    rows.delete(item.id);
    if (!row) {
      row = $("#mixerRow").content.firstElementChild.cloneNode(true);
      row.dataset.id = item.id;
      row.querySelector("img").src = item.icon;
      row.querySelector("b").textContent = row.title = item.name;
      row.querySelector("button").onclick = () => send("appMute", {id:item.id});
      const slider = row.querySelector("input");
      slider.ariaLabel = item.name + "音量";
      slider.oninput = () => {
        row.querySelector("output").textContent = slider.value + "%";
        send("appVolume", {id:item.id, value:slider.value});
      };
    }
    if (row !== list.children[index]) list.insertBefore(row, list.children[index] || null);
    const mute = row.querySelector("button"), slider = row.querySelector("input");
    mute.title = mute.ariaLabel = item.name + (item.muted ? " · 取消静音" : " · 静音");
    mute.setAttribute("aria-pressed", String(item.muted));
    icon(mute, item.muted ? "mute" : "volume");
    if (!slider.matches(":active")) {
      slider.value = item.volume;
      row.querySelector("output").textContent = item.volume + "%";
    }
  });
  for (const row of rows.values()) row.remove();
  if (!data.items.length) list.textContent = data.error || "当前输出没有应用音频";
  showPopup(audioButton, audioPanel, data);
  list.scrollTop = scroll;
}
function setVolume(level) {
  renderLevel(level, muted);
  send("volume", {value:String(level)});
}
audioMute.onclick = () => send("mute");
audioSlider.oninput = () => setVolume(audioSlider.valueAsNumber);
audioButton.onwheel = $("#audioControls").onwheel = event => {
  event.preventDefault();
  if (volume != null) setVolume(Math.max(0, Math.min(100, volume - Math.sign(event.deltaY) * 2)));
};
function showWifi(data) {
  resetWifiEditor();
  const list = $("#wifiList");
  const scroll = wifiPanel.hidden ? 0 : list.scrollTop;
  const template = $("#wifiRow").content.firstElementChild;
  list.replaceChildren(...data.items.map(item => {
    const row = template.cloneNode(true);
    row.classList.toggle("connected", item.connected);
    row.disabled = item.connected;
    row.onclick = () => send("wifiSelect", {id:item.id});
    row.querySelector("b").textContent = item.name;
    row.querySelector("span").textContent = item.connected ? "已连接" : item.saved ? "已保存" : item.secure ? "" : "开放";
    row.querySelector(".secured").toggleAttribute("hidden", !item.secure);
    row.querySelectorAll(".strength path").forEach((line, i) => {
      if (item.quality < 75 - i * 25) line.style.opacity = ".24";
    });
    row.title = item.name + " · 信号 " + item.quality + "% · " + (item.secure ? "加密" : "开放");
    return row;
  }));
  if (!data.items.length) list.textContent = data.error || (data.scanning ? "正在查找附近网络…" : "暂未发现附近的 Wi-Fi");
  $("#wifiRefresh").disabled = data.scanning;
  showPopup(wifiButton, wifiPanel, data);
  list.scrollTop = scroll;
}

const password = $("#wifiPassword"), remember = $("#wifiRemember"), join = $("#wifiJoin");
const securityNames = { open:"开放网络", WPAPSK:"WPA 个人版", WPA2PSK:"WPA2 个人版", WPA3SAE:"WPA3 个人版" };
let wifiEntry, useSaved, wifiDone;

function clearPassword() {
  password.value = "";
  password.type = "password";
  $("#wifiReveal").setAttribute("aria-pressed", "false");
  $("#wifiReveal").title = $("#wifiReveal").ariaLabel = "显示密码";
}
function resetWifiEditor() {
  clearPassword();
  remember.checked = false;
  wifiEntry = null;
  $("#wifiName").textContent = $("#wifiName").title = "";
  $("#wifiEditor").hidden = $("#wifiBack").hidden = true;
  $("#wifiList").hidden = $("#wifiRefresh").hidden = false;
}
function editWifi(data) {
  wifiEntry = data.items[0];
  wifiDone = false;
  useSaved = wifiEntry.saved;
  icon($("#wifiIdentity"), "wifi");
  $("#wifiBack").hidden = $("#wifiEditor").hidden = false;
  $("#wifiList").hidden = $("#wifiRefresh").hidden = true;
  $("#wifiName").textContent = $("#wifiName").title = wifiEntry.name;
  $("#wifiInfo").textContent = (securityNames[wifiEntry.security] || "其他认证方式") + " · 信号 " + wifiEntry.quality + "%";
  showPopup(wifiButton, wifiPanel, data);
  configureWifi();
}
function configureWifi() {
  clearPassword();
  remember.checked = false;
  const prompt = !useSaved && wifiEntry.secure && !!wifiEntry.security;
  const unsupported = !useSaved && !wifiEntry.security;
  $("#wifiSecret").hidden = !prompt;
  $("#wifiHint").hidden = prompt;
  $("#wifiHint").textContent = useSaved ? "使用此电脑已保存的网络配置" :
    unsupported ? "此网络需要预先配置，暂不支持直接连接" : "这是开放网络，无需密码";
  $("#wifiSave").hidden = useSaved || unsupported;
  $("#wifiSave span").textContent = wifiEntry.saved ? "更新已保存的密码" : "记住此网络";
  $("#wifiChange").hidden = !wifiEntry.saved || !wifiEntry.secure || !wifiEntry.security;
  $("#wifiChange").textContent = useSaved ? "使用其他密码" : "使用已保存密码";
  wifiBusy(false);
  join.disabled = unsupported;
  $("#wifiNotice").textContent = "";
  (prompt ? password : unsupported ? $("#wifiBack") : join).focus();
}
function wifiBusy(busy) {
  password.disabled = remember.disabled = $("#wifiChange").disabled = $("#wifiReveal").disabled = join.disabled = busy;
  join.textContent = busy ? "正在连接…" : "连接";
  $("#wifiEditor").setAttribute("aria-busy", String(busy));
}
function wifiResult(data) {
  if (!wifiEntry) return;
  wifiBusy(false);
  if (data.connected) {
    wifiDone = true;
    $("#wifiSecret").hidden = $("#wifiSave").hidden = $("#wifiChange").hidden = true;
    $("#wifiHint").hidden = false;
    $("#wifiHint").textContent = data.message;
    icon($("#wifiIdentity"), "tick");
    join.textContent = "完成";
    join.focus();
  } else {
    $("#wifiNotice").textContent = data.message;
    if (!$("#wifiSecret").hidden) password.focus();
  }
}
$("#wifiBack").onclick = () => {
  clearPassword();
  send("wifiBack");
};
$("#wifiChange").onclick = () => { useSaved = !useSaved; configureWifi(); };
$("#wifiReveal").onclick = event => {
  const button = event.currentTarget, reveal = password.type === "password";
  password.type = reveal ? "text" : "password";
  button.setAttribute("aria-pressed", String(reveal));
  button.title = button.ariaLabel = reveal ? "隐藏密码" : "显示密码";
  password.focus();
};
password.oninput = () => { $("#wifiNotice").textContent = ""; };
password.onkeydown = event => {
  if (event.key === "Enter" && !event.isComposing && event.keyCode !== 229) {
    event.preventDefault();
    join.click();
  }
};
join.onclick = () => {
  if (wifiDone) { $("#wifiBack").click(); return; }
  $("#wifiNotice").textContent = "";
  send("wifiJoin", {saved:String(useSaved), password:password.value, remember:String(remember.checked)});
  clearPassword();
  wifiBusy(true);
};
let chatPids = new Set();
function markChats() {
  trayButton.classList.toggle("unread", chatPids.size > 0);
  trayButton.title = trayButton.ariaLabel = chatPids.size ? "后台应用 · 有新消息" : "后台应用";
  for (const button of $("#trayIcons").children)
    button.classList.toggle("unread", chatPids.has(Number(button.dataset.pid)));
}
function showTray(data) {
  const {items} = data;
  const list = $("#trayIcons");
  list.replaceChildren(...items.map(item => {
    const button = document.createElement("button");
    const icon = document.createElement("img");
    const label = document.createElement("span");
    icon.src = item.icon;
    icon.alt = "";
    icon.draggable = false;
    label.textContent = button.title = item.name;
    button.dataset.pid = item.pid;
    button.append(icon, label);
    button.onclick = () => send("trayAction", {id: item.id, button: "left"});
    button.oncontextmenu = event => {
      event.preventDefault();
      send("trayAction", {id: item.id, button: "right"});
    };
    return button;
  }));
  markChats();
  $("#trayCount").textContent = items.length;
  showPopup(trayButton, trayPanel, data);
}
for (const button of document.querySelectorAll("[data-action]")) {
  button.onclick = () => send(button.dataset.action);
}
const captureButton = $('[data-action="snip"]');
$("#performance").oncontextmenu = event => { event.preventDefault(); send("taskmgr"); };
captureButton.oncontextmenu = event => { event.preventDefault(); send("stick"); };
document.onkeydown = event => {
  if (event.key !== "Escape" || event.isComposing || event.keyCode === 229) return;
  if (wifiEntry) $("#wifiBack").click();
  else if (!$("#controlPanel").hidden) closeControlPage();
  else if (!wifiPanel.hidden) wifiButton.click();
  else if (!audioPanel.hidden) audioButton.click();
  else if (!trayPanel.hidden) trayButton.click();
  else send("hide");
};
bridge.addEventListener("message", ({data}) => {
  if (data.type === "keys") {
    captureButton.title = "区域截图 · " + data.snipKey + "\n右键贴图 · " + data.pinKey;
  }
  if (data.type === "codex") {
    const button = $('[data-action="activity"]');
    button.hidden = !data.workKey;
    if (data.workKey) button.title = "Codex 工作状态 · " + data.workKey;
  }
  if (data.type === "dock") {
    document.body.dataset.theme = data.theme;
    $('[data-action="shelf"]').hidden = data.privacyMode;
    if (data.items) renderApps(data.pins, data.items);
    renderSystem(data.info, data.weather);
    renderFocus(data.focusDeadline, data.pausedSeconds);
    if (data.opening && !matchMedia("(prefers-reduced-motion: reduce)").matches) {
      for (const node of document.querySelectorAll("#tools,#apps,#system,#options"))
        node.animate([{opacity:.72,translate:"0 3px"},{opacity:1,translate:"0 0"}],
          {duration:155,easing:"cubic-bezier(.2,.75,.25,1)"});
    }
  }
  if (data.type === "chatAlerts") {
    chatPids = new Set(data.pids);
    markChats();
  }
  if (data.type === "tray") showTray(data);
  if (data.type === "openPopup") {
    if (["controls","bluetooth","mic","brightness"].includes(data.action)) toggleControls(data.action);
    else if (data.action === "tray") togglePopup(trayButton, "tray");
    else togglePopup(data.action === "wifi" ? wifiButton : audioButton, data.action);
  }
  if (data.type === "controls") showControls(data);
  if (data.type === "audio" || data.type === "mixer") showAudio(data);
  if (data.type === "wifi") showWifi(data);
  if (data.type === "wifiEdit") editWifi(data);
  if (data.type === "wifiResult") wifiResult(data);
  if (data.type === "popupClosed") {
    clearControls();
    resetWifiEditor();
    audioButton.setAttribute("aria-expanded", "false");
    audioPanel.hidden = true;
    $("#audioList").replaceChildren();
    $("#mixerList").replaceChildren();
    wifiButton.setAttribute("aria-expanded", "false");
    wifiPanel.hidden = true;
    $("#wifiList").replaceChildren();
    trayButton.setAttribute("aria-expanded", "false");
    trayPanel.hidden = true;
    $("#trayIcons").replaceChildren();
  }
  if (data.type === "error") {
    $("#message").textContent = data.message;
    $("#message").hidden = false;
    setTimeout(() => $("#message").hidden = true, 2000);
  }
});

