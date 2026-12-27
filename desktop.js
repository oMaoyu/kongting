"use strict";

const $ = selector => document.querySelector(selector);
const options = [...document.querySelectorAll(".toggles input")];
const desk = $("#desk"), group = $("#widgets"), settings = $("#settings");
const launcher = $("#launcher"), memo = $("#memo"), editor = $("textarea");
const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)");
const host = location.hostname === "kutei.local" && window.chrome?.webview;
const launch = new URLSearchParams(location.search);
let displayId = launch.get("display") || "";
const mainView = !displayId || launch.has("primary");
let privateView = launch.has("private");
document.body.classList.toggle("private", privateView);
let theme, layout, messageTimeout, barTimeout, clockTimeout, transition;
let savingPower = false, externalWallpaper = false;
const scenes = {
  steins: {
    name: "命运石之门", anchor: [.193, .21], weather: ["cloud", "23°", "多云"],
    music: ["cassette", "音轨"], memo: ["mail", "D-Mail"], note: "实验备忘", timer: "timer"
  },
  stage: {
    name: "舞台少女", anchor: [.775, .18], weather: ["cloud", "18°", "多云"],
    music: ["music", "乐章"], memo: ["script", "台本"], note: "排练手记", timer: "star"
  },
  pokemon: {
    name: "宝可梦", extension: ".jpg", anchor: [.155, .045], weather: ["sun", "24°", "晴"],
    music: ["phones", "音乐"], memo: ["script", "手记"], note: "冒险手记", timer: "ball"
  }
};
const themes = Object.entries(scenes).map(([key, scene], index) => {
  const image = new Image();
  image.src = "wallpapers/" + key + (scene.extension || ".png");
  image.alt = "";
  image.draggable = false;
  const button = document.createElement("button");
  button.dataset.key = key;
  button.ariaLabel = scene.name;
  button.title = scene.name + " · " + (index + 4);
  button.append(image.cloneNode(), scene.name);
  $("#themes").append(button);
  image.id = key;
  $(".wall").append(image);
  return button;
});
const pad = n => String(n).padStart(2, "0");
const icon = (node, name) => node.querySelector("use").setAttribute("href", "#" + name);
const defaultLayout = () => ({ size: 100, off: [] });
// 仅壁纸来源沿用原来的分屏设置。
let originalDisplay = read("originalDisplay");
if (displayId && mainView && !originalDisplay) {
  originalDisplay = displayId;
  save("originalDisplay", displayId);
}
let layouts = read("layouts") || {};
let screens = [], widgetDisplay = read("widgetDisplay");
let immersive = false;
const savedFocus = read("focus") || {};
let duration = savedFocus.duration || 1500;
let remaining = savedFocus.remaining ?? null, deadline = savedFocus.deadline || 0;
const audio = $("#audio"), files = $("#files");
let playlist = [], index = 0;
let cloudSong = null, queueOpen = false, followingPlayer;

function storageKey(key) {
  return key === "wallpaperMode" && displayId && displayId !== originalDisplay
    ? "kutei.display." + displayId + "." + key : "kutei." + key;
}

function read(key) {
  try { return JSON.parse(localStorage.getItem(storageKey(key))); }
  catch { return null; }
}

function save(key, value) {
  try { localStorage.setItem(storageKey(key), JSON.stringify(value)); }
  catch { notify("浏览器未允许本地保存"); return false; }
  return true;
}

function notify(message) {
  if (privateView || group.inert || savingPower || document.hidden) return;
  const status = $("#status");
  const emblem = $(".quick svg").cloneNode(true);
  icon(emblem, theme ? scenes[theme].timer : "star");
  const label = document.createElement("span");
  label.textContent = message;
  status.replaceChildren(emblem, label);
  status.hidden = false;
  clearTimeout(messageTimeout);
  messageTimeout = setTimeout(() => status.hidden = true, 2400);
}

function selectTheme(key) {
  if (key === theme) return;
  const initial = !theme;
  theme = key;
  if (!initial || mainView) save("theme", theme);
  if (initial || group.inert || reduceMotion.matches || !document.startViewTransition) {
    renderTheme();
    return;
  }
  transition = document.startViewTransition(renderTheme);
  // 连续切换会取消上一次尚未完成的截图。
  transition.ready.catch(error => {
    if (error.name !== "AbortError") throw error;
  });
}

function renderTheme() {
  document.body.dataset.theme = theme;
  if (host) host.postMessage({ type: "theme", key: theme });
  layout = layouts[theme] ??= defaultLayout();
  const scene = scenes[theme];
  themes.forEach(button => {
    const selected = button.dataset.key === theme;
    button.setAttribute("aria-pressed", selected);
    $("#" + button.dataset.key).classList.toggle("selected", selected);
  });
  $("#original").href = $("#" + theme).src;
  if (!host) {
    const [symbol, temperature, weather] = scene.weather;
    icon($("#weather"), symbol);
    $("#weather span").textContent = temperature;
    $("#weather").title = weather + " · 主题示例天气";
  }
  const [musicIcon, musicLabel] = scene.music || ["music", "音乐"];
  const [memoIcon, memoLabel] = scene.memo || ["pen", "便签"];
  icon($("#musicButton"), musicIcon);
  icon($("#memoButton"), memoIcon);
  $("#musicButton span").textContent = musicLabel;
  $("#memoButton span").textContent = memoLabel;
  $("#memo strong").textContent = scene.note || "便签";
  updateFocus();
  renderClock(new Date());
  applyLayout();
  refresh();
  if (!group.inert && !reduceMotion.matches) enterScene();
}

function enterScene() {
  const parts = group.querySelectorAll(".face, .quick, #track, #queue, #noteLine");
  parts.forEach((part, i) => {
    if (part.hidden) return;
    part.animate(
      [{ opacity: 0, translate: "0 13px" }, { opacity: 1, translate: "0 0" }],
      { duration: 440, delay: 185 + i * 55, easing: "cubic-bezier(.16,.82,.22,1)", fill: "backwards" }
    );
  });

}

function rearrange() {
  if (reduceMotion.matches) return applyLayout();
  const parts = [...group.querySelectorAll(".face, .quick > *, #track, #queue, #noteLine")];
  const before = parts.map(part => part.getBoundingClientRect());
  applyLayout();
  const scale = group.getBoundingClientRect().width / group.offsetWidth;
  parts.forEach((part, i) => {
    const prior = before[i], next = part.getBoundingClientRect();
    if (!next.width) return;
    const x = (prior.x - next.x) / scale, y = (prior.y - next.y) / scale;
    const start = prior.width ? {translate: x + "px " + y + "px"} : {opacity: 0, translate: "0 6px"};
    part.animate([start, {opacity: 1, translate: "0 0"}], {duration: 260, easing: "cubic-bezier(.2,.78,.2,1)"});
  });
}

function applyLayout() {
  const off = key => privateView ? key !== "time" || layout.off.includes("time") :
    immersive ? !["time", "music"].includes(key) : layout.off.includes(key);
  for (const box of options) box.checked = !layout.off.includes(box.value);
  $("#scale").value = layout.size;
  $("output").value = layout.size + "%";
  $("#clock").hidden = $("#date").hidden = off("time");
  $(".face").hidden = off("time") && off("weather");
  $(".face").classList.toggle("weather-only", off("time"));
  $("#weather").hidden = off("weather");
  $("#musicButton").hidden = off("music");
  syncMusic();
  $("#track").hidden = off("music") || (!playlist.length && !cloudSong);
  $("#queue").hidden = $("#track").hidden || !queueOpen;
  $("#focus").hidden = off("focus");
  $("#memoButton").hidden = off("memo");
  renderNote();
  $(".quick").hidden = off("memo") && off("focus") && off("music");
  group.hidden = $(".face").hidden && $(".quick").hidden;
  window.ambient?.sync();
  place();
}

function showWidgets() {
  const active = screens.includes(widgetDisplay) ? displayId === widgetDisplay : mainView;
  group.style.visibility = active ? "" : "hidden";
}

function place() {
  if (group.hidden) return;
  const narrow = innerWidth <= innerHeight;
  const [x, y] = layout.position || (narrow ? [.5, theme === "pokemon" ? .07 : .58] : scenes[theme].anchor);
  const w = group.offsetWidth, h = group.offsetHeight;
  const bottom = $("#bar").offsetTop - 10;
  const scale = Math.min(layout.size / 100, (innerWidth - 16) / w, (bottom - 8) / h);
  group.style.transform = "scale(" + scale + ")";
  group.style.left = Math.max(8, Math.min(innerWidth - w * scale - 8, innerWidth * x - w * scale / 2)) + "px";
  group.style.top = Math.max(8, Math.min(bottom - h * scale, innerHeight * y)) + "px";
}

function settingsOpen(open) {
  if (settings.hidden === !open) return;
  settings.hidden = !open;
  $("#customize").setAttribute("aria-expanded", open);
  showBar();
}

$("#customize").onclick = () => settingsOpen(settings.hidden);
function markOption(container, mode) {
  for (const button of $(container).children) {
    button.setAttribute("aria-pressed", button.dataset.mode === mode);
  }
}
for (const button of $("#startupMode").children) {
  button.onclick = () => {
    if (save("startupMode", button.dataset.mode)) markOption("#startupMode", button.dataset.mode);
  };
}
function setWallpaperMode(mode) {
  markOption("#wallpaperMode", mode);
  host.postMessage({type: "wallpaperMode", mode});
}
function showWallpaper(source) {
  const fallback = source === "fallback";
  const auto = $("#wallpaperMode [data-mode=auto]");
  auto.textContent = fallback ? "重试跟随" : "自动跟随";
  auto.title = fallback ? "显卡重置后已恢复主题壁纸，点击重试 Wallpaper Engine" : "Wallpaper Engine 显示壁纸时自动跟随，退出后恢复空庭";
  externalWallpaper = source === "engine" || source === "system";
  document.body.classList.toggle("external", externalWallpaper);
  $("#original").hidden = externalWallpaper || fallback;
  $("#wallpaperSource").hidden = !externalWallpaper && !fallback;
  $("#wallpaperSource").textContent = fallback ? "已恢复主题壁纸" : source === "engine" ? "Wallpaper Engine" : "系统壁纸";
  window.ambient?.refresh();
}
for (const button of $("#duration").children) {
  button.onclick = () => {
    duration = Number(button.dataset.mode);
    if (remaining === 0) remaining = null;
    markOption("#duration", button.dataset.mode);
    saveFocus();
    updateFocus();
    if (remaining !== null) notify("下轮专注 " + duration / 60 + " 分钟");
  };
}

function startupTheme(mode) {
  const explicit = location.hash.slice(1);
  if (Object.hasOwn(scenes, explicit)) return explicit;
  const keys = Object.keys(scenes);
  const previous = read("theme");
  const index = keys.indexOf(previous);
  if (index < 0) return keys[0];
  if (mode === "last") return previous;
  const step = mode === "random" ? 1 + Math.floor(Math.random() * (keys.length - 1)) : 1;
  return keys[(index + step) % keys.length];
}
$("#defaults").onclick = () => {
  layout = layouts[theme] = defaultLayout();
  rearrange();
  save("layouts", layouts);
  refresh();
};
settings.oninput = event => {
  layout.off = options.filter(box => !box.checked).map(box => box.value);
  layout.size = Number($("#scale").value);
  if (event.target.type === "range") applyLayout();
  else rearrange();
};
settings.onchange = () => { save("layouts", layouts); refresh(); };

group.onpointerdown = event => {
  if (event.button !== 0 || event.target.closest("button, #queue")) return;
  const bounds = group.getBoundingClientRect();
  const dx = bounds.left + bounds.width / 2 - event.clientX;
  const dy = bounds.top - event.clientY;
  group.setPointerCapture(event.pointerId);
  group.classList.add("moving");
  if (host && displayId) {
    const drag = { type: "widgetDrag", dx: Math.round(dx / bounds.width * 1000),
      dy: Math.round(dy / bounds.height * 1000) };
    group.onpointermove = () => host.postMessage({ ...drag, done: false });
    group.addEventListener("lostpointercapture", () => host.postMessage({ ...drag, done: true }), {once: true});
    return;
  }
  group.onpointermove = pointer => {
    layout.position = [(pointer.clientX + dx) / innerWidth, (pointer.clientY + dy) / innerHeight];
    place();
  };
};
group.onlostpointercapture = () => {
  group.onpointermove = null;
  group.classList.remove("moving");
  if (!host || !displayId) save("layouts", layouts);
};
window.addEventListener("resize", place);
new ResizeObserver(place).observe(group);

function showTubes(part, value) {
  if (!part.children.length) part.replaceChildren(document.createElement("i"), document.createElement("i"));
  for (let i = 0; i < 2; i++) {
    const tube = part.children[i];
    if (tube.textContent !== value[i]) tube.textContent = value[i];
  }
}

function renderClock(now) {
  for (const [part, value] of [[$("#hours"), pad(now.getHours())], [$("#minutes"), pad(now.getMinutes())]]) {
    if (theme === "steins") {
      showTubes(part, value);
      continue;
    }
    if (!part.children.length && part.textContent === value) continue;
    if (part.textContent && !reduceMotion.matches && !group.inert) {
      part.animate([{ opacity: 0, translate: "0 -.1em" }, { opacity: 1, translate: "0 0" }], { duration: 320, easing: "ease-out" });
    }
    part.textContent = value;
  }
  $("#clock").dateTime = pad(now.getHours()) + ":" + pad(now.getMinutes());
  $("#day").textContent = theme === "steins" ? [now.getFullYear(), pad(now.getMonth()+1), pad(now.getDate())].join(".")
    : (now.getMonth() + 1) + "月" + now.getDate() + "日";
  $("#week").textContent = "星期" + "日一二三四五六"[now.getDay()];
}

function refresh() {
  clearTimeout(clockTimeout);
  window.ambient?.refresh();
  if (document.hidden || savingPower) return;
  const now = new Date();
  const showSeconds = theme === "steins" && !$("#clock").hidden && !group.inert;
  if ($("#clock").dateTime !== pad(now.getHours()) + ":" + pad(now.getMinutes())) renderClock(now);
  if (showSeconds) showTubes($("#seconds"), pad(now.getSeconds()));
  if (deadline) updateFocus();
  const untilMinute = 60000 - now.getTime() % 60000;
  const untilTick = showSeconds ? 1000 - now.getMilliseconds() : untilMinute;
  const countdownVisible = !group.inert && !$("#focus").hidden;
  let untilCountdown = untilMinute;
  if (deadline) {
    const left = deadline - now.getTime();
    untilCountdown = countdownVisible ? (left - 1) % 1000 + 1 : left;
  }
  clockTimeout = setTimeout(refresh, Math.min(untilTick, untilCountdown) + 8);
}
document.addEventListener("visibilitychange", refresh);

function saveFocus() {
  save("focus", { duration, remaining, deadline });
}

function syncFocus() {
  if (host) host.postMessage({ type: "focus", deadline: String(deadline), paused: String(deadline ? 0 : remaining || 0) });
}

function updateFocus() {
  if (deadline) {
    remaining = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
    if (!remaining) {
      deadline = 0;
      saveFocus();
      notify("本轮专注结束，休息一下");
    }
  }
  const toggle = $("#toggleTimer");
  toggle.title = deadline ? "暂停专注" : remaining === null ? "开始专注" : remaining ? "继续专注" : "再来一轮";
  toggle.classList.toggle("running", !!deadline);
  icon(toggle, deadline ? "pause" : remaining === null ? scenes[theme].timer : "play");
  const seconds = remaining ?? duration;
  $("#toggleTimer span").textContent = pad(Math.floor(seconds / 60)) + ":" + pad(seconds % 60);
  $("#resetTimer").hidden = !deadline && remaining === null;
}

$("#toggleTimer").onclick = () => {
  if (deadline) {
    remaining = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
    deadline = 0;
  } else {
    remaining = remaining || duration;
    deadline = Date.now() + remaining * 1000;
  }
  saveFocus();
  syncFocus();
  updateFocus();
  refresh();
};
$("#resetTimer").onclick = () => {
  deadline = 0;
  remaining = null;
  saveFocus();
  syncFocus();
  updateFocus();
  refresh();
};

function renderNote() {
  const notes = host ? read("notes") : null;
  const pinned = notes?.find(item => item.pinned);
  const text = (notes ? pinned?.text || "" : editor.value).trim().split(/\r?\n/)[0];
  const line = $("#noteLine");
  line.hidden = $("#memoButton").hidden || !text;
  line.classList.toggle("done", !!pinned?.done);
  if (line.textContent !== text) line.textContent = text;
}

editor.value = read("note") || "";
window.addEventListener("storage", event => {
  if (event.key === "kutei.theme") selectTheme(read("theme"));
  if (event.key === "kutei.startupMode") markOption("#startupMode", read("startupMode"));
  if (event.key === "kutei.layouts") {
    layouts = read("layouts") || {};
    layout = layouts[theme] ??= defaultLayout();
    applyLayout();
  }
  if (event.key === "kutei.notes") renderNote();
  if (event.key === "kutei.focus") {
    const focus = read("focus");
    if (!focus) return;
    ({ duration, remaining, deadline } = focus);
    markOption("#duration", String(duration));
    updateFocus();
    refresh();
  }
});
editor.oninput = () => {
  $("#saveState").textContent = save("note", editor.value) ? "已保存到本机" : "未能保存";
};
$("#memoButton").onclick = $("#noteLine").onclick = event => {
  if (host) return host.postMessage({ type: event.currentTarget.id === "noteLine" ? "editPinned" : "notes" });
  memo.showModal();
  editor.focus();
};
$("#done").onclick = () => memo.close();
memo.onclose = applyLayout;
for (const dialog of [memo, launcher, $("#weatherPicker")]) {
  dialog.onclick = e => {
    if (e.target === dialog && !dialog.matches(":hover")) dialog.close();
  };
}

function playTrack(number) {
  index = (number + playlist.length) % playlist.length;
  if (audio.src) URL.revokeObjectURL(audio.src);
  audio.src = URL.createObjectURL(playlist[index]);
  $("#pick").textContent = playlist[index].name.replace(/\.[^.]+$/, "");
  window.ambient?.track(playlist[index]);
  if (host) host.postMessage({ type: "localSong", name: $("#pick").textContent });
  playAudio();
}
function playAudio() {
  audio.play().catch(error => {
    if (error.name !== "AbortError") notify("无法播放，请更换音频文件");
  });
}
const music = action => host.postMessage({ type: "music", action });
const onCloud = () => host && !playlist.length;

function syncMusic() {
  if (!host) return;
  const enabled = !group.inert && !$("#musicButton").hidden && !playlist.length;
  if (followingPlayer === enabled) return;
  followingPlayer = enabled;
  if (!enabled && queueOpen) toggleQueue(false);
  host.postMessage({ type: "followPlayer", enabled: String(enabled) });
}

function toggleQueue(open) {
  queueOpen = open;
  $("#showQueue").setAttribute("aria-expanded", String(open));
  $("#queue").hidden = !open || $("#track").hidden;
  if (open) {
    $("#songs").textContent = "正在读取…";
    music("queue");
  }
}

function renderQueue(data) {
  if (!queueOpen) return;
  const songs = $("#songs");
  $("#queue strong").textContent = data?.total ? "播放队列 · " + data.total : "播放队列";
  if (!data?.rows.length) {
    songs.textContent = "请在网易云中查看完整列表";
    return;
  }
  const rows = data.rows.map((label, i) => {
    const row = document.createElement("div");
    row.title = row.textContent = label;
    row.setAttribute("role", "listitem");
    row.setAttribute("aria-current", String(i === data.current));
    return row;
  });
  songs.replaceChildren(...rows);
  const active = rows[data.current];
  songs.scrollTop = active ? active.offsetTop - songs.offsetTop - 2 * active.offsetHeight : 0;
}

function renderPlayer(song) {
  const changed = song?.title !== cloudSong?.title || song?.artist !== cloudSong?.artist;
  cloudSong = song;
  if (playlist.length) return;
  const pick = $("#pick");
  $("#track").classList.toggle("cloud", !!song);
  $("#showQueue").hidden = !song;
  $("#musicButton").title = song ? "展开或收起播放队列" : "打开网易云音乐";
  if (song) {
    const title = document.createElement("strong"), artist = document.createElement("small");
    title.textContent = song.title;
    artist.textContent = song.artist || "网易云音乐";
    pick.title = [song.title, song.artist, "打开网易云音乐"].filter(Boolean).join(" · ");
    pick.replaceChildren(title, artist);
    playButton(song.playing);
    if (queueOpen && changed) toggleQueue(true);
    if (changed && !reduceMotion.matches && !privateView && !savingPower && !document.hidden && !group.inert) {
      pick.animate([{ opacity: .2, translate: "0 4px" }, { opacity: 1, translate: "0 0" }], { duration: 280 });
    }
  } else toggleQueue(false);
  applyLayout();
}

$("#musicButton").onclick = () => {
  if (!host) return files.click();
  if (playlist.length) {
    audio.pause();
    URL.revokeObjectURL(audio.src);
    audio.removeAttribute("src");
    playlist = [];
    window.ambient?.clear();
    renderPlayer(cloudSong);
  }
  if (cloudSong) toggleQueue(!queueOpen);
  else music("open");
};
$("#pick").onclick = () => onCloud() ? music("open") : files.click();
$("#showQueue").onclick = () => toggleQueue(!queueOpen);
$("#fullQueue").onclick = () => music("full");
$("#localAudio").onclick = () => files.click();
files.onchange = () => {
  if (!files.files.length) return;
  const selected = [...files.files];
  files.value = "";
  const tracks = selected.filter(file => !/\.lrc$/i.test(file.name));
  window.ambient?.lyrics(selected.filter(file => /\.lrc$/i.test(file.name)));
  if (!tracks.length) {
    if (playlist.length) window.ambient?.track(playlist[index]);
    else notify("请同时选择音频和同名 LRC 歌词");
    return;
  }
  toggleQueue(false);
  $("#showQueue").hidden = true;
  $("#track").classList.remove("cloud");
  $("#pick").title = "更换本地音乐";
  if (host) $("#musicButton").title = "返回网易云音乐";
  playlist = tracks;
  if (layout.off.includes("music")) {
    layout.off = layout.off.filter(key => key !== "music");
    save("layouts", layouts);
  }
  settingsOpen(false);
  playTrack(0);
  applyLayout();
};
$("#previous").onclick = () => onCloud() ? music("previous") : playTrack(index - 1);
$("#nextTrack").onclick = () => onCloud() ? music("next") : playTrack(index + 1);
$("#playPause").onclick = () => onCloud() ? music("toggle") : audio.paused ? playAudio() : audio.pause();
audio.onended = () => { if (index + 1 < playlist.length) playTrack(index + 1); };
audio.onplay = audio.onpause = () => {
  if (playlist.length) {
    playButton(!audio.paused);
    window.ambient?.sync();
  }
};
function playButton(playing) {
  icon($("#playPause"), playing == null ? "playToggle" : playing ? "pause" : "play");
  $("#playPause").ariaLabel = playing == null ? "播放或暂停" : playing ? "暂停" : "播放";
}

function showBar() {
  clearTimeout(barTimeout);
  desk.classList.remove("away");
  if ((host || document.fullscreenElement) && settings.hidden) {
    barTimeout = setTimeout(() => desk.classList.add("away"), 2800);
  }
}
function toggleClean() {
  transition?.skipTransition();
  const quiet = desk.classList.toggle("quiet");
  $("#bar").inert = group.inert = quiet;
  syncMusic();
  $("#status").hidden = true;
  settingsOpen(false);
  refresh();
}
function switchFullscreen() {
  const request = document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
  request.catch(() => notify("请使用浏览器的全屏功能"));
}
document.onfullscreenchange = () => {
  const full = document.fullscreenElement;
  icon($("#fullscreen"), full ? "shrink" : "expand");
  $("#fullscreen").dataset.hint = full ? "退出全屏 · F" : "全屏 · F";
  $("#fullscreen").setAttribute("aria-label", full ? "退出全屏" : "全屏");
  showBar();
};
desk.onpointermove = e => {
  if (document.fullscreenElement) showBar();
};
$(".wall").onclick = () => {
  if (group.inert) toggleClean();
  else if (queueOpen) toggleQueue(false);
  else settingsOpen(false);
};
$("#clean").onclick = toggleClean;
$("#fullscreen").onclick = switchFullscreen;
themes.forEach(button => {
  button.onclick = () => {
    selectTheme(button.dataset.key);
    if (location.hash) history.replaceState(null, "", "#" + theme);
    if (!host) showBar();
  };
});

const commands = [
  ["音乐", "music yy yinyue", () => files.click()],
  ["便签", "note bq bianqian 备忘录", () => $("#memoButton").click()],
  ["番茄钟", "timer focus fqz 专注", () => {
    if ($("#focus").hidden) {
      layout.off = layout.off.filter(key => key !== "focus");
      applyLayout();
      save("layouts", layouts);
    }
    $("#toggleTimer").click();
  }],
  ...themes.map(button => [button.ariaLabel, "主题 " + button.dataset.key, () => button.click()]),
  ["纯壁纸", "clean", toggleClean],
  ["微信", "wx weixin wechat"], ["网易云音乐", "wyy netease"],
  ["Visual Studio Code", "vscode"], ["Google Chrome", "谷歌浏览器"]
];
const query = $("#query"), results = $("#results");
function search() {
  const input = query.value.trim().toLowerCase();
  results.replaceChildren();
  if (!input) return;
  for (const [name, tags, run] of commands) {
    if (!(name + " " + tags).toLowerCase().includes(input)) continue;
    const button = document.createElement("button");
    const hint = document.createElement("small");
    hint.textContent = run ? "↵" : "示例应用";
    button.textContent = name === "番茄钟" ? $("#toggleTimer").title : name;
    button.append(hint);
    if (!results.children.length) button.className = "selected";
    button.onclick = () => {
      launcher.close();
      if (run) run();
      else notify("预览模式，不启动本机应用");
    };
    results.append(button);
  }
  if (!results.children.length) {
    const empty = document.createElement("p");
    empty.textContent = "没有匹配项，试试「便签」或 wx";
    results.append(empty);
  }
}
$("#find").onclick = () => {
  settingsOpen(false);
  if (host) return host.postMessage({ type: "search" });
  query.value = "";
  search();
  launcher.showModal();
  query.focus();
};
$(".searchBox button").onclick = () => launcher.close();
query.oninput = search;
query.onkeydown = event => {
  if (event.isComposing) return;
  const selected = results.querySelector(".selected");
  if (!selected) return;
  if (event.key === "Enter") {
    event.preventDefault();
    selected.click();
  }
  if (event.key === "ArrowDown" || event.key === "ArrowUp") {
    event.preventDefault();
    const next = event.key === "ArrowDown" ? selected.nextElementSibling || results.firstElementChild
      : selected.previousElementSibling || results.lastElementChild;
    selected.classList.remove("selected");
    next.classList.add("selected");
    next.scrollIntoView({ block: "nearest" });
  }
};
document.onkeydown = event => {
  if (event.isComposing || event.repeat || document.querySelector("dialog[open]")) return;
  const key = event.key.toLowerCase();
  if ((event.ctrlKey || event.metaKey) && key === "k" && !group.inert) {
    event.preventDefault();
    $("#find").click();
    return;
  }
  if (event.ctrlKey || event.metaKey || event.altKey) return;
  if (key === "escape") {
    if (group.inert) toggleClean();
    else if (queueOpen) toggleQueue(false);
    else settingsOpen(false);
  }
  if (key === "h") toggleClean();
  if (!host && key === "f") switchFullscreen();
  if (/^[456]$/.test(key)) themes[Number(key) - 4].click();
  if (event.target === $("#scale")) return;
  if (key === "arrowleft" || key === "arrowright") {
    const current = themes.findIndex(button => button.dataset.key === theme);
    themes[(current + (key === "arrowleft" ? -1 : 1) + themes.length) % themes.length].click();
  }
};

if (host) {
  document.body.classList.add("native");
  $("#wallpaperRow").hidden = false;
  for (const button of $("#wallpaperMode").children) {
    button.onclick = () => {
      if (save("wallpaperMode", button.dataset.mode)) setWallpaperMode(button.dataset.mode);
    };
  }
  $("#localAudio").hidden = false;
  $("#musicButton").title = "打开网易云音乐";
  $("#fullscreen").hidden = true;
  $("#clips").hidden = $("#exit").hidden = false;
  $("#clips").onclick = () => host.postMessage({ type: "clips" });
  $("#exit").onclick = () => host.postMessage({ type: "exit" });
  host.addEventListener("message", ({data}) => {
    if (data.type === "screens") {
      screens = data.ids;
      showWidgets();
    }
    if (data.type === "widgetPosition") {
      widgetDisplay = data.id;
      group.style.visibility = displayId === data.id ? "" : "hidden";
      if (displayId !== data.id) return;
      const rect = group.getBoundingClientRect();
      layout.position = [data.x + data.dx * rect.width / innerWidth, data.y + data.dy * rect.height / innerHeight];
      place();
      if (data.done) {
        save("widgetDisplay", displayId);
        save("layouts", layouts);
      }
    }
    if (data.type === "wallpaper") showWallpaper(data.source);
    if (data.type === "display" && displayId !== data.id) {
      displayId = data.id;
      layouts = read("layouts") || {};
      theme = null;
      loadDisplay(true);
    }
    if (data.type === "privacy") {
      privateView = data.enabled;
      document.body.classList.toggle("private", privateView);
      if (privateView) {
        transition?.skipTransition();
        $("#status").hidden = true;
        toggleQueue(false);
        for (const dialog of document.querySelectorAll("dialog[open]")) dialog.close();
      }
      applyLayout();
      refresh();
    }
    if (data.type === "notice") notify(data.message);
    if (data.type === "scene") {
      settingsOpen(false);
      immersive = data.scene === "immersive";
      if (group.inert !== (data.scene === "game")) toggleClean();
      if (data.scene === "rest" && Object.hasOwn(scenes, data.restTheme)) selectTheme(data.restTheme);
      applyLayout();
      refresh();
    }
    if (data.type === "settings") {
      if (group.inert) toggleClean();
      settingsOpen(data.open || settings.hidden);
    }
    if (data.type === "power") {
      savingPower = data.saving;
      window.ambient?.setBattery(!!data.eco);
      if (!savingPower) {
        renderClock(new Date());
        if (deadline) updateFocus();
      }
      refresh();
    }
    if (data.type === "clean") toggleClean();
    if (data.type === "toggleFocus") $("#toggleTimer").click();
    if (data.type === "focusEnded") { updateFocus(); refresh(); }
    if (data.type === "player") renderPlayer(data.song);
    if (data.type === "queue") renderQueue(data.data);
    if (data.type === "musicError") { toggleQueue(false); notify(data.message); }
    if (data.type === "theme") themes.find(b => b.dataset.key === data.key)?.click();
    if (data.type === "keys") {
      $("#find").dataset.hint = "搜索 · " + data.shortcut;
      $("#clips").dataset.hint = "剪贴板 · " + data.clipKey;
      $("#memoButton").title = "备忘录 · " + data.noteKey;
    }
  });
  desk.classList.add("away");

}

function loadDisplay(resume) {
  const startupMode = read("startupMode") || "order";
  if (host) {
    const mode = read("wallpaperMode");
    setWallpaperMode(mode === "theme" || mode === "system" ? mode : "auto");
  }
  markOption("#startupMode", startupMode);
  showWidgets();
  selectTheme(startupTheme(resume || !mainView ? "last" : startupMode));
}
markOption("#duration", String(duration));
loadDisplay(launch.has("resume"));
if (mainView) syncFocus();

