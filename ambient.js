"use strict";

window.ambient = (() => {
  const air = $("#air"), sky = air.getContext("2d");
  const sound = $("#soundscape"), spectrum = $("#spectrum"), bars = spectrum.getContext("2d");
  const lyric = $("#lyric");
  let weather = "", effect = "", tint, points = [], frame, nextFrame, weatherPaint, barsPaint, eco = false;
  let context, source, analyser, bins, frequencies, drawing = false, metering = false;
  let lyricFiles = new Map(), lines = [], currentLine = -1;

  for (const id of ["lighting", "atmosphere"]) {
    for (const button of $("#" + id).children) button.onclick = () => {
      layout[id] = button.dataset.mode;
      save("layouts", layouts);
      sync();
    };
  }

  function dayPart(hour) {
    if (hour < 5 || hour >= 20) return "night";
    if (hour < 10) return "dawn";
    return hour < 17 ? "afternoon" : "dusk";
  }

  function sync() {
    markOption("#lighting", layout.lighting || "auto");
    markOption("#atmosphere", layout.atmosphere || "auto");
    tint = getComputedStyle(document.body).getPropertyValue("--accent").trim();
    refresh();
  }

  function refresh() {
    const awake = !document.hidden && !savingPower && !group.inert;
    const lighting = layout.lighting || "auto";
    const part = lighting === "auto" ? dayPart(new Date().getHours()) : lighting;
    if (desk.dataset.light !== part) desk.dataset.light = part;
    let mode = layout.atmosphere || "auto";
    if (mode === "auto") mode = (host ? weather : scenes[theme].weather[0]) || "off";
    if (mode === "moonClear") mode = "sun";
    if (desk.dataset.weather !== mode) desk.dataset.weather = mode;
    const next = awake && !externalWallpaper && !reduceMotion.matches && mode !== "off" ? mode : "";
    if (effect !== next) {
      effect = next;
      restartWeather();
    }
    const visible = awake && !privateView && !$("#track").hidden;
    const show = visible && !reduceMotion.matches && !layout.off.includes("spectrum");
    const local = !!(show && playlist.length && !audio.paused && source);
    const meter = !!(show && host && !playlist.length && cloudSong?.playing);
    if (drawing !== local) {
      drawing = local;
      if (drawing) {
        source.connect(analyser);
        paintSpectrum();
      } else {
        source.disconnect(analyser);
        clearTimeout(nextFrame);
        cancelAnimationFrame(barsPaint);
      }
    }
    if (metering !== meter) {
      metering = meter;
      host.postMessage({type: "meter", enabled: String(meter)});
      bars.clearRect(0, 0, spectrum.width, spectrum.height);
    }
    spectrum.hidden = !(local || meter);
    spectrum.title = local ? "本地音乐 · 实时频谱" : "系统输出 · 声道电平";
    sound.hidden = !visible || (spectrum.hidden && !lines.length);
    if (visible && lines.length) syncLine();
  }

  function restartWeather() {
    clearTimeout(frame);
    cancelAnimationFrame(weatherPaint);
    air.hidden = !effect;
    if (!effect) {
      air.width = 1;
      points = [];
      return;
    }
    const scale = Math.min(1, (eco ? 920 : 1360) / Math.max(innerWidth, innerHeight));
    air.width = Math.round(innerWidth * scale);
    air.height = Math.round(innerHeight * scale);
    const count = { rain: 144, snow: 88, sun: 42, cloud: 20 }[effect];
    points = Array.from({length: eco ? Math.ceil(count * .6) : count}, () => ({
      x: Math.random(), y: Math.random(), z: .25 + Math.random() * .75, phase: Math.random() * 6.28
    }));
    paintWeather();
  }

  function paintWeather() {
    const w = air.width, h = air.height, time = performance.now() / 1000;
    const rain = effect === "rain", snow = effect === "snow";
    sky.clearRect(0, 0, w, h);
    if (effect === "sun") {
      const x = w * ({ steins:.62, stage:.29, pokemon:.78 }[theme] + .022 * Math.sin(time * .31));
      const beam = sky.createLinearGradient(0, 0, 0, h * .72);
      beam.addColorStop(0, desk.dataset.light === "night" ? "#cbcfff" : "#ffedbd");
      beam.addColorStop(1, "transparent");
      sky.fillStyle = beam;
      sky.globalAlpha = .08 + .03 * Math.sin(time * .43);
      for (const offset of [0, .08]) {
        const left = x + w * offset;
        sky.beginPath();
        sky.moveTo(left, 0);
        sky.lineTo(left + w * (offset ? .01 : .04), 0);
        sky.lineTo(left - h * .2, h * .72);
        sky.lineTo(left - h * .38, h * .72);
        sky.fill();
      }
    }
    sky.strokeStyle = "#d0eaff";
    sky.fillStyle = snow ? "#ffffff" : tint;
    for (const p of points) {
      const speed = rain ? .65 : snow ? .046 : -.014;
      const y = ((p.y + time * speed * p.z) % 1 + 1) % 1 * (h + 38) - 19;
      let x = p.x * (w + 66) - 33;
      if (rain) {
        x -= (y - h / 2) * .11;
        sky.globalAlpha = .1 + p.z * .32;
        sky.lineWidth = .5 + p.z * .8;
        sky.beginPath();
        sky.moveTo(x, y);
        sky.lineTo(x - 2.4 * p.z, y + 22 * p.z);
        sky.stroke();
      } else {
        x += Math.sin(time * .5 + p.phase) * (snow ? 18 : 11);
        sky.globalAlpha = snow ? .24 + p.z * .6 : (.31 + .26 * Math.sin(time + p.phase)) * p.z;
        sky.beginPath();
        sky.arc(x, y, (snow ? 2.7 : 1.9) * p.z, 0, Math.PI * 2);
        sky.fill();
      }
    }
    frame = setTimeout(() => { weatherPaint = requestAnimationFrame(paintWeather); },
      eco ? (rain ? 76 : 120) : rain ? 35 : snow ? 48 : 78);
  }

  function audioGraph() {
    if (!context) {
      context = new AudioContext();
      analyser = context.createAnalyser();
      analyser.fftSize = 2048;
      analyser.smoothingTimeConstant = .78;
      analyser.maxDecibels = -18;
      bins = new Uint8Array(analyser.frequencyBinCount);
      const step = context.sampleRate / analyser.fftSize;
      frequencies = Array.from({length: 41}, (_, i) =>
        Math.min(bins.length, Math.max(1, Math.round(40 * Math.pow(380, i / 40) / step))));
      source = context.createMediaElementSource(audio);
      source.connect(context.destination);
    }
    if (context.state === "suspended") context.resume();
  }

  function paintSpectrum() {
    analyser.getByteFrequencyData(bins);
    bars.clearRect(0, 0, spectrum.width, spectrum.height);
    bars.fillStyle = tint;
    for (let i = 0; i < 40; i++) {
      let peak = bins[frequencies[i]] || 0;
      for (let k = frequencies[i] + 1; k < frequencies[i + 1]; k++) peak = Math.max(peak, bins[k]);
      const height = 3 + peak / 255 * 50;
      bars.beginPath();
      bars.roundRect(i * 16 + 3, (54 - height) / 2, 10, height, 5);
      bars.fill();
    }
    nextFrame = setTimeout(() => { barsPaint = requestAnimationFrame(paintSpectrum); }, eco ? 75 : 35);
  }

  function paintLevels(peaks) {
    if (!metering) return;
    bars.clearRect(0, 0, 640, 54);
    const height = 44 / peaks.length;
    bars.fillStyle = tint;
    peaks.forEach((peak, i) => {
      const active = Math.round(46 * Math.sqrt(peak / 1000));
      for (let j = 0; j < 46; j++) {
        bars.globalAlpha = j < active ? .95 : .18;
        bars.fillRect(j * 14, i * height + 8, 10, height * .68);
      }
    });
    bars.globalAlpha = 1;
  }

  const stem = name => name.replace(/\.[^.]+$/, "").normalize().toLowerCase();
  function lyrics(files) {
    lyricFiles = new Map(files.map(file => [stem(file.name), file]));
  }

  function parseLrc(buffer) {
    let text;
    try { text = new TextDecoder("utf-8", {fatal:true}).decode(buffer); }
    catch { text = new TextDecoder("gb18030").decode(buffer); }
    const offset = Number(text.match(/\[offset:\s*([+-]?\d+)\]/i)?.[1] || 0) / 1000;
    const entries = [];
    for (const row of text.split(/\r?\n/)) {
      const caption = row.replace(/\[\d+:\d+(?:[.:]\d+)?\]/g, "").replace(/<\d+:\d+(?:\.\d+)?>/g, "").trim();
      for (const match of row.matchAll(/\[(\d+):(\d{1,2})(?:[.:](\d{1,3}))?\]/g)) {
        entries.push({time: Number(match[1]) * 60 + Number(match[2]) +
          Number("0." + (match[3] || "0")) - offset, caption});
      }
    }
    return entries.sort((a, b) => a.time - b.time);
  }

  async function track(file) {
    lines = [];
    currentLine = -1;
    lyric.hidden = true;
    lyric.textContent = "";
    if (file && window.AudioContext) {
      try { audioGraph(); }
      catch { notify("当前设备暂不支持频谱显示"); }
    }
    refresh();
    const lrc = file && lyricFiles.get(stem(file.name));
    if (!lrc) return;
    if (lrc.size > 2 * 1024 * 1024) return notify("歌词文件过大");
    try {
      const buffer = await lrc.arrayBuffer();
      if (file !== playlist[index] || lrc !== lyricFiles.get(stem(file.name))) return;
      lines = parseLrc(buffer);
      if (!lines.length) notify("未找到 LRC 时间标签");
      refresh();
    } catch { notify("无法读取本地歌词"); }
  }

  function syncLine() {
    if (sound.hidden || !lines.length) return;
    const now = audio.currentTime;
    let i = currentLine;
    while (i >= 0 && lines[i].time > now) i--;
    while (i + 1 < lines.length && lines[i + 1].time <= now) i++;
    if (currentLine === i) return;
    currentLine = i;
    lyric.textContent = lines[i]?.caption || "";
    lyric.hidden = !lyric.textContent;
    if (!lyric.hidden && !reduceMotion.matches)
      lyric.animate([{opacity:.2, translate:"0 4px"}, {opacity:1, translate:"0 0"}], {duration:200});
  }

  audio.addEventListener("timeupdate", syncLine);
  audio.addEventListener("seeked", syncLine);
  reduceMotion.addEventListener("change", refresh);
  window.addEventListener("resize", () => { if (effect) restartWeather(); });
  if (host) host.addEventListener("message", ({data}) => {
    if (data.type === "levels") paintLevels(data.peaks);
  });
  sync();
  return {
    sync, refresh, track, lyrics,
    setBattery(on) {
      if (eco === on) return;
      eco = on;
      if (effect && !savingPower) restartWeather();
    },
    clear() {
      lyricFiles.clear();
      track(null);
      if (context?.state === "running") context.suspend();
    },
    weather(symbol) { weather = symbol; refresh(); }
  };
})();
