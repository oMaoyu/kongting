"use strict";

if (host) {
  const picker = $("#weatherPicker");
  const choices = [...picker.querySelectorAll("[data-city]")];
  const defaults = [
    { key: "sheyang", name: "射阳", lat: 33.77, lon: 120.26 },
    { key: "tokyo", name: "东京", lat: 35.69, lon: 139.69 }
  ];
  const saved = read("weatherCustom");
  let cities = saved ? [...defaults, saved] : defaults;
  let selected = read("weatherCity") || "sheyang";
  let current = cities[0], lastUpdate = 0;
  const channel = new BroadcastChannel("kutei.weather");
  const query = $("#cityQuery"), matches = $("#cityMatches");

  async function searchCities(text) {
    const params = new URLSearchParams({ count: 8, language: "zh" });
    // 地名库中的中文名称有时不带行政后缀。
    const name = text.replace("，", ",");
    for (const term of new Set([name, name.replace(/^(.{2,})[市县区]$/, "$1")])) {
      params.set("name", term);
      const response = await fetch("https://geocoding-api.open-meteo.com/v1/search?" + params, {
        signal: AbortSignal.timeout(8000), referrerPolicy: "no-referrer", credentials: "omit"
      });
      if (!response.ok) throw new Error();
      const { results } = await response.json();
      if (!results?.length) continue;
      return results.filter(place => place.name && Number.isFinite(place.latitude) && Number.isFinite(place.longitude))
        .map(({name, country, admin1, admin2, latitude, longitude}) => ({
          key: "custom", name, lat: latitude, lon: longitude,
          region: [...new Set([country, admin1, admin2])].filter(part => part && part !== name).join(" · ")
        }));
    }
    return [];
  }

  $("#citySearch").onsubmit = async event => {
    event.preventDefault();
    const text = query.value.trim();
    if (text.length < 2) {
      matches.textContent = "请输入至少两个字或字母";
      query.focus();
      return;
    }
    const submit = $("#citySearch button");
    submit.disabled = true;
    matches.textContent = "正在搜索…";
    try {
      const results = await searchCities(text);
      if (text !== query.value.trim()) return;
      matches.textContent = results.length ? "" : "没有找到城市，试试其他名称或拼音";
      for (const city of results) {
        const button = document.createElement("button");
        const name = document.createElement("span"), region = document.createElement("small");
        name.textContent = city.name;
        region.textContent = city.region;
        button.title = [city.name, city.region].join(" · ");
        button.append(name, region);
        button.onclick = () => selectCity("custom", city);
        matches.append(button);
      }
    } catch {
      if (text === query.value.trim()) matches.textContent = "城市搜索失败，请检查网络后重试";
    } finally {
      submit.disabled = false;
    }
  };
  query.oninput = () => matches.replaceChildren();
  picker.onclose = () => { query.value = ""; matches.replaceChildren(); };

  function condition({ weather_code: code, is_day: day }) {
    if (code < 2) return [day ? "sun" : "moonClear", "晴"];
    if (code <= 3) return ["cloud", code === 2 ? "多云" : "阴"];
    if (code <= 48) return ["cloud", "雾"];
    if ((code >= 71 && code <= 77) || code === 85 || code === 86) return ["snow", "雪"];
    return ["rain", code >= 95 ? "雷雨" : "雨"];
  }

  function displayWeather() {
    for (const button of choices) button.setAttribute("aria-pressed", selected === button.dataset.city);
    for (const city of cities) {
      const button = picker.querySelector('[data-city="' + city.key + '"]');
      if (city.key === "custom") {
        button.hidden = false;
        button.querySelector("span").textContent = city.name;
        button.querySelector("small").textContent = city.region;
        button.title = city.name + " · " + city.region;
      }
      const report = city.weather;
      const label = report ? condition(report)[1] + "  " + Math.round(report.temperature_2m) + "°" : "—";
      button.querySelector("b").textContent = label;
    }
    const report = current.weather;
    const [symbol, label] = report ? condition(report) : ["cloud", "天气暂不可用"];
    window.ambient?.weather(report ? symbol : "");
    icon($("#weather"), symbol);
    const name = current.name.length > 9 ? current.name.slice(0, 8) + "…" : current.name;
    const temperature = report ? Math.round(report.temperature_2m) + "°" : "—";
    $("#weather span").textContent = name + " " + temperature;
    $("#weather").title = current.name + " · " + label + " · 点击切换";
    if (mainView) {
      const dockLabel = (name.length <= 4 ? name : label) + " " + temperature;
      host.postMessage({ type: "weather", label: report ? dockLabel : "" });
      channel.postMessage({type: "report", selected, cities, current, source: $("#weatherSource").textContent});
    }
  }

  async function updateWeather() {
    const refresh = $("#weatherRefresh");
    if (refresh.disabled) return;
    refresh.disabled = true;
    const targets = [...cities];
    $("#weatherSource").textContent = "Open-Meteo · 正在更新";
    if (selected === "auto") {
      try {
        const {coords} = await new Promise((resolve, reject) => navigator.geolocation.getCurrentPosition(
          resolve, reject, { enableHighAccuracy: false, maximumAge: 600000, timeout: 9000 }));
        if (selected !== "auto") {
          refresh.disabled = false;
          return updateWeather();
        }
        const lat = Number(coords.latitude.toFixed(1)), lon = Number(coords.longitude.toFixed(1));
        current = cities.find(c => Math.abs(c.lat - lat) < .2 && Math.abs(c.lon - lon) < .2);
        if (!current) {
          current = { name: "当地", lat, lon };
          targets.push(current);
        }
      } catch {
        if (selected === "auto") {
          selected = current.key || "sheyang";
          save("weatherCity", selected);
          notify("定位不可用，已保留手动城市");
        }
      }
    }
    if (selected !== "auto") current = cities.find(c => c.key === selected) || cities[0];
    displayWeather();
    try {
      const params = new URLSearchParams({
        latitude: targets.map(c => c.lat).join(","),
        longitude: targets.map(c => c.lon).join(","),
        current: "temperature_2m,weather_code,is_day", timezone: "auto"
      });
      const response = await fetch("https://api.open-meteo.com/v1/forecast?" + params, {
        signal: AbortSignal.timeout(10000), referrerPolicy: "no-referrer", credentials: "omit"
      });
      if (!response.ok) throw new Error();
      const data = await response.json();
      targets.forEach((city, i) => { city.weather = data[i].current; });
      lastUpdate = Date.now();
      $("#weatherSource").textContent = "Open-Meteo · " + new Date().toTimeString().slice(0,5) + " 更新";
    } catch {
      if (Date.now() - lastUpdate > 3600000) targets.forEach(c => c.weather = null);
      $("#weatherSource").textContent = lastUpdate ? "Open-Meteo · 更新失败" : "天气暂不可用";
    } finally {
      refresh.disabled = false;
      displayWeather();
      // 搜索选中的新城市可能还不在这次请求里。
      if (!targets.includes(current)) updateWeather();
    }
  }

  $("#weather").onclick = () => picker.showModal();
  $("#weatherPicker header button").onclick = () => picker.close();
  $("#weatherRefresh").onclick = () => mainView ? updateWeather() : channel.postMessage({type: "refresh"});
  function choose(key, city) {
    if (key === "auto" && $("#weatherRefresh").disabled) {
      $("#weatherSource").textContent = "更新中，请稍后再选定位";
      displayWeather();
      return;
    }
    if (city) {
      cities = [...defaults, city];
      save("weatherCustom", city);
    }
    selected = key;
    save("weatherCity", selected);
    if (selected === "auto") updateWeather();
    else {
      current = cities.find(c => c.key === selected);
      displayWeather();
      if (!current.weather) updateWeather();
    }
  }
  function selectCity(key, city) {
    picker.close();
    if (mainView) choose(key, city);
    else channel.postMessage({type: "choose", key, city});
  }
  for (const button of choices) button.onclick = () => selectCity(button.dataset.city);
  channel.onmessage = ({data}) => {
    if (mainView) {
      if (data.type === "refresh") updateWeather();
      if (data.type === "choose") choose(data.key, data.city);
      if (data.type === "ready") displayWeather();
    } else if (data.type === "report") {
      selected = data.selected;
      cities = data.cities;
      current = data.current;
      $("#weatherSource").textContent = data.source;
      displayWeather();
    }
  };
  const interval = 15 * 60 * 1000;
  let weatherTimer;
  function scheduleWeather(paused) {
    clearInterval(weatherTimer);
    if (paused) return;
    if (Date.now() - lastUpdate >= interval) updateWeather();
    weatherTimer = setInterval(updateWeather, interval);
  }
  if (mainView) {
    host.addEventListener("message", ({data}) => {
      if (data.type === "weatherPower") scheduleWeather(data.saving);
    });
    scheduleWeather(false);
  } else channel.postMessage({type: "ready"});
}
