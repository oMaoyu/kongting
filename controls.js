"use strict";

const centerButton = $("#controlButton"), centerPanel = $("#controlPanel");
const control = (command, arg) => send("control", {command, ...arg});
const micSlider = $("#micLevel"), deviceList = $("#deviceList");
function toggleControls(page = "controls") {
  const box = centerButton.getBoundingClientRect();
  const left = Math.max(0, Math.min(innerWidth - 320, Math.round(box.left + box.width / 2 - 160)));
  send("controls", {left:String(left), page});
}
centerButton.onclick = $("#powerLevel").onclick = $("#centerClose").onclick = () => toggleControls();
$("#audioMic").onclick = () => toggleControls("mic");
$("#chooseInput").onclick = $("#backToBluetooth").onclick = () => control("choose");
$("#micMute").onclick = () => control("mute");
$("#scanDevices").onclick = () => control("scan");
$("#radio").onclick = () => control("radio");
$("#acceptPair").onclick = () => answerPair(true);
$("#rejectPair").onclick = () => answerPair(false);

function answerPair(accept) {
  $("#acceptPair").disabled = $("#rejectPair").disabled = true;
  control("answer", {accept:String(accept)});
}

function closeControlPage() {
  if (!$("#pairConfirm").hidden) answerPair(false);
  else if (!$("#backToBluetooth").hidden) control("choose");
  else toggleControls();
}

function clearControls() {
  centerPanel.hidden = true;
  centerButton.setAttribute("aria-expanded", "false");
  deviceList.replaceChildren();
  $("#pairConfirm b").textContent = $("#pairConfirm [role=status]").textContent = "";
  $("#pairConfirm").hidden = true;
  $("#displays").replaceChildren();
}

function setGauge(slider, value) {
  slider.disabled = value == null;
  slider.value = value ?? 0;
  slider.style.setProperty("--level", slider.value + "%");
  slider.nextElementSibling.textContent = value == null ? "—" : slider.value + "%";
  slider.setAttribute("aria-valuetext", slider.nextElementSibling.textContent);
}
micSlider.oninput = () => {
  setGauge(micSlider, micSlider.value);
  control("level", {value:micSlider.value});
};

function renderBrightness(view) {
  const rows = $("#displays");
  if (!view.screens.length) {
    const empty = $("#displayRow").content.firstElementChild.cloneNode(true);
    const text = document.createElement("span");
    text.textContent = view.loading ? "正在读取亮度…" : "当前屏幕不支持亮度调节";
    empty.replaceChildren(empty.querySelector("svg"), text);
    rows.replaceChildren(empty);
    return;
  }
  view.screens.forEach((screen, index) => {
    let row = rows.children[index];
    if (row?.dataset.id !== screen.id) {
      const next = $("#displayRow").content.firstElementChild.cloneNode(true);
      next.dataset.id = screen.id;
      if (row) row.replaceWith(next); else rows.append(next);
      row = next;
      const slider = row.querySelector("input");
      slider.ariaLabel = row.title = screen.name + "亮度";
      let last = 0;
      const apply = () => {
        if (slider.dataset.sent === slider.value) return;
        last = performance.now();
        slider.dataset.sent = slider.value;
        control("brightness", {id:screen.id, value:slider.value});
      };
      slider.oninput = () => {
        setGauge(slider, slider.value);
        if (performance.now() - last >= 75) apply();
      };
      slider.onchange = apply;
    }
    const slider = row.querySelector("input");
    if (!slider.matches(":active")) {
      setGauge(slider, screen.value);
      slider.dataset.sent = slider.value;
    }
  });
  while (rows.children.length > view.screens.length) rows.lastElementChild.remove();
}

function renderPeripherals(view) {
  const {choosing, bluetooth:bt, busy, pairName} = view;
  const devices = choosing ? view.inputs : bt.items;
  const radio = $("#radio"), scan = $("#scanDevices");
  radio.hidden = scan.hidden = choosing;
  radio.setAttribute("aria-checked", String(bt.state === "On"));
  radio.disabled = busy || !["On","Off"].includes(bt.state);
  radio.title = bt.state === "On" ? "关闭蓝牙" : "开启蓝牙";
  scan.disabled = busy || bt.state !== "On";
  $("#backToBluetooth").hidden = !choosing;
  $("#deviceBar strong").textContent = choosing ? "输入设备" : "蓝牙";
  icon($("#deviceBar"), choosing ? "mic" : "bluetooth");
  $("#centerNotice").textContent = view.notice;
  $("#centerNotice").hidden = !view.notice || !!pairName;
  deviceList.hidden = !!pairName;
  $("#pairConfirm").hidden = !pairName;
  $("#pairConfirm b").textContent = pairName || "";
  $("#pairConfirm [role=status]").textContent = !pairName ? "" :
    view.code ? "两端显示的数字是否都是 " + view.code + "？" : "与此设备配对？";
  if (pairName) {
    $("#acceptPair").disabled = $("#rejectPair").disabled = false;
    return;
  }
  deviceList.ariaLabel = choosing ? "输入设备" : "蓝牙设备";
  const scroll = deviceList.scrollTop;
  deviceList.replaceChildren(...devices.map(item => {
    const row = $("#peripheral").content.firstElementChild.cloneNode(true);
    const status = row.querySelector("small");
    const label = row.querySelector("em");
    icon(row, item.kind);
    row.title = row.querySelector("span").textContent = item.name || "蓝牙设备";
    if (choosing) {
      row.classList.toggle("on", item.current);
      row.setAttribute("aria-pressed", String(item.current));
      label.textContent = item.current ? "使用中" : "切换";
      row.title += " · 设为默认和通话输入";
      row.onclick = () => control("input", {id:item.id});
    } else {
      row.classList.toggle("on", item.connected);
      if (item.connected && item.battery != null) {
        status.className = "charge";
        status.innerHTML = '<svg viewBox="0 0 26 24"><use href="#battery"/><rect x="4" y="8.5" height="7" fill="currentColor" stroke="none"/></svg>';
        status.querySelector("rect").setAttribute("width", item.battery * .15);
        status.append(item.battery + "%");
      } else if (item.connected) status.textContent = "已连接";
      const canLink = item.audio || (item.ble && (!item.connected || item.held));
      label.textContent = canLink ? (item.connected || item.held ? "断开" : "连接") :
        !item.paired ? "配对" : item.connected ? "" : "已配对";
      row.disabled = busy || (!canLink && item.paired);
      if (!canLink && item.paired) row.title += " · 由设备或系统管理连接";
      row.onclick = () => control("device", {id:item.id});
    }
    return row;
  }));
  const empty = {Loading:"正在读取蓝牙…",Off:"蓝牙已关闭",Unavailable:"未检测到蓝牙适配器",
    Disabled:"蓝牙不可用",Error:"暂时无法读取蓝牙设备",On:"让耳机进入配对模式后，点「查找」"};
  if (!devices.length) deviceList.textContent = choosing ? "暂无可用麦克风" : (empty[bt.state] || "蓝牙不可用");
  deviceList.scrollTop = scroll;
}

function showControls(data) {
  const view = data.items;
  renderBrightness(view);
  const mic = view.inputs.find(input => input.current);
  const name = $("#chooseInput b"), mute = $("#micMute");
  name.title = name.textContent = mic?.name || (view.loading ? "读取中…" : "未连接");
  $("#chooseInput").setAttribute("aria-expanded", String(view.choosing));
  $("#chooseInput").disabled = view.busy;
  if (!micSlider.matches(":active")) setGauge(micSlider, view.level.volume);
  mute.disabled = view.level.volume == null;
  mute.setAttribute("aria-pressed", String(view.level.muted));
  mute.title = mute.ariaLabel = view.level.muted ? "取消麦克风静音" : "麦克风静音";
  icon(mute, view.level.muted ? "micOff" : "mic");
  renderPeripherals(view);
  showPopup(centerButton, centerPanel, data);
}
