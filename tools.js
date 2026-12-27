"use strict";

const utilityPanel = (() => {
  const root = $("#utilityPanel");
  const pages = {
    home: ["command", "工具箱"], text: ["text","文本工具"], reminders: ["notify","快速提醒"],
    services: ["activity","本地服务"], windows: ["app","窗口管理"], sound: ["level","智能音频"], health: ["running","健康中心"],
    games: ["game","Steam 游戏中心"]
  };
  let current, body, textValue, sort = "memory", refresh;
  const trigger = (op, value="", options={}) => send("utility", {op,value,...options});
  function node(tag, className, text) {
    const el = document.createElement(tag);
    if (className) el.className = className;
    if (text != null) el.textContent = text;
    return el;
  }
  function button(label, fn, symbol, css) {
    const b = node("button",css);
    if (symbol) b.append(glyph(symbol));
    b.append(document.createTextNode(label));
    b.onclick = fn;
    return b;
  }
  function row(title, detail) {
    const r = node("div","utilityRow"), info = node("div","info");
    info.append(node("div","name",title));
    if (detail) info.append(node("div","detail",detail));
    info.title = detail ? title + " · " + detail : title;
    r.append(info);
    return r;
  }
  function hide() {
    clearTimeout(refresh);
    current = textValue = "";
    root.hidden = true;
    root.replaceChildren();
  }
  function open(page, value="",autoFormat=false) {
    if (privateView && ["text","reminders"].includes(page)) page = "home";
    hide();
    current = page;
    textValue = value;
    root.hidden = false;
    query.value = pages[page][1];
    body = node("div","toolBody");
    if (page !== "home") {
      const bar = node("div","toolHead");
      bar.append(button("工具箱",()=>open("home"),"command"));
      if (page === "games") {
        const input = node("input","gameFilter serviceFilter");
        input.type = "search";
        input.placeholder = "搜索游戏名或 App ID";
        input.ariaLabel = "搜索 Steam 游戏";
        input.disabled = true;
        bar.append(input,node("small","gameCount","读取中…"));
      }
      if (["health","services","sound","windows","games"].includes(page))
        bar.append(button("刷新",()=>open(page),"sync"));
      root.append(bar);
    }
    root.append(body);
    if (page === "text") textEditor(value,autoFormat);
    else body.append(node("div","toolEmpty",["health","services"].includes(page) ? "正在采样…" : ""));
    trigger("page",page);
  }
  function receive(message) {
    if (message.type === "toolStart") { if (message.page !== current || message.value) open(message.page,message.value,message.autoFormat); return; }
    if (message.page !== current || current === "text") return;
    const pos = body.scrollTop;
    body.replaceChildren();
    ({home, reminders, health, services, windows:windowList, sound, games})[current](message.data);
    body.scrollTop = pos;
  }
  function home(data) {
    const grid = node("div","toolGrid");
    for (const [key,[icon,name]] of Object.entries(pages).slice(1)) {
      const tile = button(name,()=>open(key),icon);
      if (key === "games") tile.className = "steamTile";
      tile.disabled = privateView && ["text","reminders"].includes(key);
      if (key === "text" && selectionKey) tile.title = "选中文字后按 " + selectionKey;
      if (key === "reminders" && data.reminders && !tile.disabled) tile.append(node("small","",data.reminders));
      grid.append(tile);
    }
    body.append(grid);
    for (const [op,name,enabled,description] of [
      ["privacy","隐私模式",data.privacyMode,"隐藏便签、贴图和提醒，暂停剪贴板记录"],
      ["island","灵动岛",data.island,"微信与 QQ 消息、切歌、音量和输出设备变化"],
      ["snap","窗口吸附",data.snap,"按住 Shift 拖到屏幕两侧或四角"]
    ]) {
      const r = row(name,description), toggle = button("",()=>trigger(op),null,"switcher");
      if (op === "privacy" && privacyKey) r.append(node("small","",privacyKey));
      toggle.setAttribute("aria-label",name);
      toggle.setAttribute("aria-pressed",String(enabled));
      r.append(toggle);
      body.append(r);
    }
    const r = row("开发编辑器",data.editor);
    if (data.custom) r.append(button("恢复默认",()=>trigger("autoEditor")));
    r.append(button("选择程序",()=>trigger("editor"),"folder"));
    body.append(r);
  }
  function identify(value) {
    const v = value.trim();
    if (/^#[\da-f]{3}(?:[\da-f]{3})?$/i.test(v)) {
      const hex = v.length === 4 ? [...v.slice(1)].map(x=>x+x).join("") : v.slice(1);
      return {label:"颜色",color:v,other:"rgb("+hex.match(/../g).map(n=>parseInt(n,16)).join(", ")+")"};
    }
    const rgb = v.match(/^rgb\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$/i);
    if (rgb && rgb.slice(1).every(n=>+n<256)) return {label:"颜色",color:v,other:"#"+rgb.slice(1).map(n=>(+n).toString(16).padStart(2,"0")).join("").toUpperCase()};
    if (/^https?:\/\/\S+$/i.test(v)) return {label:"链接",url:v};
    if (/\.[\w-]+(["']?,? line |[:(])\d+/i.test(v)) return {label:"报错位置",source:true};
    if (/^"?[a-z]:[\\/]/i.test(v)) return {label:"文件路径",path:v.split(/\r?\n/)[0].replace(/^"|"$/g,"")};
    if (/^[{[]/.test(v)) return {label:"JSON",json:true};
    if (/\b(func|class|const|def|import|package|return|function|using|public|select)\b.+[;({\n]/i.test(v)) return {label:"代码",code:true};
    return {label:"文本"};
  }

  function textEditor(value,autoFormat) {
    const box = node("textarea","textBox"), actions = node("div","textActions"), extra = node("div","toolExtra");
    box.spellcheck = false;
    box.placeholder = "粘贴文字、路径、颜色、报错或 JSON" + (selectionKey ? "，也可以选中文字后按 " + selectionKey : "");
    box.value = value;
    const copy = content => trigger("copyText",content);
    function format(space) {
      try { JSON.parse(box.value); }
      catch { extra.textContent = "JSON 格式有误，原文已保留"; return; }
      // 只变更字符串外的空白，避免大整数、重复字段、转义符被重新序列化。
      const tokens = box.value.match(/"(?:\\.|[^"\\])*"|[{}[\],:]|[^\s{}[\],:"]+/g);
      let level = 0;
      const line = () => "\n" + " ".repeat(space * level);
      box.value = space ? tokens.map((part,i)=>{
        if (part === "{" || part === "[") {
          level++;
          return part + (["}","]"].includes(tokens[i+1]) ? "" : line());
        }
        if (part === "}" || part === "]") {
          level--;
          return (["{","["].includes(tokens[i-1]) ? "" : line()) + part;
        }
        return part === "," ? ","+line() : part === ":" ? ": " : part;
      }).join("") : tokens.join("");
      update();
    }
    function translate() {
      const content = box.value.trim();
      if (content.length > 1500) { extra.textContent = "请选取不超过 1500 字进行翻译"; return; }
      const target = /[\u4e00-\u9fff]/.test(content) ? "en" : "zh-CN";
      extra.replaceChildren(node("span","","仅本次把上方文字发给 Google 翻译？"),
        button("继续",()=>trigger("url","https://translate.google.com/?sl=auto&tl="+target+"&text="+encodeURIComponent(content)+"&op=translate"),null,"positive"),
        button("取消",()=>extra.replaceChildren()));
    }
    function update() {
      const content = box.value.trim(), hint = identify(content);
      extra.replaceChildren();
      actions.replaceChildren();
      if (!content) return;
      if (hint.json) actions.append(button("格式化",()=>format(2)),button("压缩",()=>format(0)));
      if (hint.url) actions.append(button("打开网址",()=>trigger("url",hint.url)));
      if (hint.path) actions.append(button("定位路径",()=>trigger("locate",hint.path),"folder"));
      if (hint.source) actions.append(button("定位代码",()=>trigger("source",content),"project"));
      if (hint.color) {
        const swatch = node("span","swatch");
        swatch.style.background = hint.color;
        extra.append(swatch,button("复制 "+hint.other,()=>copy(hint.other)));
      }
      if (hint.code) actions.append(button("复制代码块",()=>copy("```\n"+box.value+"\n```")));
      actions.append(button("复制",()=>copy(box.value),"copy","positive"),
        button("记便签",()=>{
          if (content.length > 3000) { extra.textContent = "单条便签最多 3000 字"; return; }
          show("notes");
          const input = $("#noteInput");
          input.value = content;
          input.dispatchEvent(new Event("input"));
        },"notes"),
        button("搜索",()=>{ show("search"); query.value = content; fetchRows(); },"search"),
        button("在线翻译",translate));
    }
    box.oninput = update;
    body.append(box,actions,extra);
    update();
    if (autoFormat) format(2);
    box.focus();
    box.scrollTop = 0;
  }

  function reminders(items) {
    const composer = node("form","reminderForm"), input = node("input");
    input.placeholder = "30分钟后提醒我看部署结果";
    input.maxLength = 260;
    input.value = textValue;
    const submit = button("添加",null,"notify","positive");
    composer.append(input,submit);
    composer.onsubmit = e => { e.preventDefault(); if (input.value.trim()) { trigger("remind",input.value); textValue = ""; } };
    input.oninput = () => textValue = input.value;
    body.append(composer);
    input.focus();
    if (!items.length) body.append(node("div","toolEmpty","还没有提醒"));
    for (const item of items) {
      const r = row(item.title,item.time);
      if (item.due) r.classList.add("due");
      r.append(button("推迟 10 分钟",()=>trigger("later",item.id)),button("完成",()=>trigger("done",item.id),"check"));
      body.append(r);
    }
  }

  function size(bytes) {
    return bytes >= 1073741824 ? (bytes/1073741824).toFixed(1)+" GB" : Math.round(bytes/1048576)+" MB";
  }
  const cpu = n => n == null ? "—" : n+"%";
  function services(items) {
    const input = node("input","serviceFilter");
    input.placeholder = "筛选进程名、PID 或端口";
    body.append(input);
    if (!items.length) body.append(node("div","toolEmpty","没有监听中的应用"));
    for (const item of items) {
      const r = row(item.name+"  ·  "+item.port,"PID "+item.pid+"   ·   CPU "+cpu(item.cpu)+"   ·   "+size(item.memory));
      if (item.host) {
        const visit = tls => trigger("website",item.host,{pid:item.pid,port:item.port,tls});
        r.append(button("HTTP",()=>visit(false)),button("HTTPS",()=>visit(true)));
      } else r.append(node("small","","仅绑定指定地址"));
      r.append(button("复制端口",()=>trigger("copyText",String(item.port))));
      body.append(r);
    }
    input.oninput = () => {
      for (const r of body.querySelectorAll(".utilityRow")) r.hidden = !r.textContent.toLowerCase().includes(input.value.trim().toLowerCase());
    };
    input.focus();
  }
  function games(items) {
    const input = $(".gameFilter"), grid = node("div","gameGrid");
    const empty = node("div","toolEmpty",items.length ? "没有匹配的游戏" : "未找到已安装的 Steam 游戏");
    body.append(grid,empty);
    input.oninput = () => {
      const q = input.value.trim().toLowerCase();
      const matches = items.filter(g => (g.name+" "+g.original+" "+g.id).toLowerCase().includes(q));
      $(".gameCount").textContent = matches.length+" 款";
      grid.replaceChildren();
      empty.hidden = matches.length > 0;
      for (const g of matches) {
        const card = node("div","gameCard");
        const launch = button("",()=>trigger("launchGame",String(g.id)),null,"gameLaunch");
        launch.title = "启动 "+g.name+(g.name === g.original ? "" : " · "+g.original);
        const cover = node("div","gameCover");
        if (g.cover) {
          const image = node("img");
          image.alt = ""; image.loading = "lazy"; image.src = g.cover;
          cover.append(image);
        } else cover.append(glyph("game"));
        launch.append(cover,node("span","name",g.name));
        const folder = button("",()=>trigger("gameFolder",String(g.id)),"folder","gameFolder");
        folder.title = "打开安装目录 · "+g.drive;
        folder.ariaLabel = "打开 "+g.name+" 安装目录";
        card.append(launch,folder);
        grid.append(card);
      }
      body.scrollTop = 0;
    };
    input.onkeydown = e => {
      if (e.key === "Enter" && !e.isComposing && input.value.trim()) {
        e.preventDefault();
        grid.querySelector(e.ctrlKey ? ".gameFolder" : ".gameLaunch")?.click();
      }
    };
    input.disabled = false;
    input.oninput();
    input.focus();
  }
  function health(data) {
    const {info,sample,sensors:s} = data;
    const panel = node("div","sensorPanel");
    const cards = node("div","healthCards");
    const degrees = value => value == null ? "—" : value+"°C";
    const vram = s.vramUsed == null || !s.vramTotal ? "—" : (s.vramUsed/1024).toFixed(1)+" / "+(s.vramTotal/1024).toFixed(1)+" GiB";
    const state = ({battery:"放电",charging:"充电",plugged:"已接电",full:"已充满"})[info.powerState] || "";
    const rate = sample.watts == null ? state : (sample.watts < 0 ? "充入 " : "放电 ")+Math.abs(sample.watts)+" W";
    const readings = [["CPU",cpu(info.cpu)],["内存",cpu(info.memory)],["CPU 温度",degrees(s.cpuTemp),s.cpuSource],
      ["GPU",cpu(s.gpuLoad)],["显存",vram],["GPU 温度",degrees(s.gpuTemp)]];
    for (const [name,value,source] of readings) {
      const card = node("div");
      if (source) card.title = source;
      card.append(node("small","",name),node("strong","",value));
      cards.append(card);
    }
    panel.append(cards);
    const caption = node("div","sensorCaption");
    caption.append(node("small","",s.gpuName || "未检测到显卡读数"));
    if (s.fanPercent != null) caption.append(node("small","","显卡风扇目标 "+cpu(s.fanPercent)));
    if (s.liquidTemp != null) caption.append(node("small","","冷却液 "+degrees(s.liquidTemp)));
    panel.append(caption);
    const fans = node("div","fanGrid");
    for (const fan of s.fans) {
      const meter = node("div");
      meter.append(node("small","name",fan.name),node("span","",fan.rpm+" RPM"));
      meter.title = fan.name;
      fans.append(meter);
    }
    if (s.fans.length) panel.append(fans);
    else panel.append(node("small","noFans","未读取到风扇转速，请检查 FanControl 是否运行"));
    body.append(panel);
    if (info.battery != null) body.append(row("电池  "+info.battery+"%",rate));
    for (const disk of sample.disks) {
      const r = row(disk.Name,"可用 "+size(disk.free)+" / "+size(disk.total));
      const meter = node("progress");
      meter.value = disk.total-disk.free; meter.max = disk.total;
      r.append(meter);
      body.append(r);
    }
    const head = node("div","toolHead");
    head.append(node("small","",sample.rows.length+" 个进程"));
    for (const [field,name] of [["cpu","按 CPU"],["memory","按内存"]]) {
      const sortButton = button(name,()=>{sort=field;receive({page:current,data});});
      sortButton.setAttribute("aria-pressed",String(sort===field));
      head.append(sortButton);
    }
    body.append(head);
    for (const p of sample.rows.sort((a,b)=>(b[sort]??-1)-(a[sort]??-1))) {
      const r = row(p.name,"PID "+p.pid);
      r.append(node("span","measure",cpu(p.cpu)),node("span","measure",size(p.memory)));
      body.append(r);
    }
    clearTimeout(refresh);
    refresh = setTimeout(()=>trigger("page","health"),4500);
  }
  function windowList({items,transferKey}) {
    if (transferKey) $(".toolHead").lastElementChild.before(node("small","","移动当前窗口  "+transferKey));
    if (!items.length) body.append(node("div","toolEmpty","没有可调整的应用窗口"));
    for (const item of items) {
      const r = row(item.name,item.title);
      const layout = node("div","snapGrid");
      for (const [op,label] of [["left","左半屏"],["right","右半屏"],["tl","左上"],["tr","右上"],["bl","左下"],["br","右下"]]) {
        const b = button("",()=>trigger("window",op,{id:item.id}),null,"snap "+op);
        b.title = label; b.ariaLabel = label;
        layout.append(b);
      }
      if (item.destination) r.append(button("移到"+item.destination,()=>trigger("window","transfer",{id:item.id}),null,"moveScreen"));
      r.append(layout,button(item.top ? "取消置顶" : "置顶",()=>trigger("window","topmost",{id:item.id}),"pin"),
        button("还原",()=>trigger("window","restore",{id:item.id})));
      body.append(r);
    }
  }
  function sound(data) {
    if (data.id) {
      const levels = {};
      const slide = (name,n,change) => {
        const r = row(name), slider = node("input"), out = node("span","measure",n+"%");
        slider.type = "range"; slider.ariaLabel = name; slider.value = n;
        slider.oninput = ()=>{ out.textContent = slider.value+"%"; change(+slider.value); };
        r.append(slider,out);
        body.append(r);
      };
      let master = data.volume;
      slide(data.name,master,n=>master=n);
      for (const app of data.apps) {
        levels[app.path] = app.volume;
        slide(app.name,app.volume,n=>levels[app.path]=n);
      }
      const apply = node("div","toolHead");
      apply.append(node("small","","切换到此输出或应用重新发声时套用"),button("保存并应用",()=>trigger("saveSound",data.id,{volume:master,apps:levels}),"check","positive"));
      body.append(apply);
    } else body.append(node("div","toolEmpty","暂无音频输出"));
    for (const preset of data.saved) {
      const r = row(preset.name,preset.volume+"%  ·  "+preset.count+" 个应用");
      r.append(button("停用预设",()=>trigger("forgetSound",preset.id)));
      body.append(r);
    }
  }
  return {open,receive,hide,identify,back(){ if(current==="home")return false; open("home"); return true; }};
})();
