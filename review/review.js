"use strict";

const $ = sel => document.querySelector(sel);
const all = sel => [...document.querySelectorAll(sel)];
const paths = {
  plus:"M12 4v16M4 12h16",cloud:"M7 19h11a4 4 0 1 0 .5-8A7 7 0 0 0 5 9a5 5 0 0 0 2 10Z",
  refresh:"M20 10a8 8 0 0 0-14-4L3 9m0-6v6h6m-5 5a8 8 0 0 0 14 4l3-3m0 6v-6h-6",
  panel:"M4 3h16q2 0 2 2v14q0 2-2 2H4q-2 0-2-2V5q0-2 2-2M9 3v18",
  folder:"M2 6q0-2 2-2h6l3 3h7q2 0 2 2v9q0 2-2 2H4q-2 0-2-2ZM2 10h20",
  history:"M3 11a9 9 0 1 1 2 7m-2-13v6h6m3-4v5l4 2",
  work:"M5 4h4l2-2h2l2 2h4q2 0 2 2v13q0 2-2 2H5q-2 0-2-2V6q0-2 2-2ZM3 11h18m-11 3h4",
  compare:"M5 4v12m0 0a2.5 2.5 0 1 0 .01 0M19 20V8m0 0a2.5 2.5 0 1 0-.01 0M2 7l3-3 3 3m8 10 3 3 3-3",
  branch:"M6 3v13m0 0a2.6 2.6 0 1 0 .01 0M6 16c0-7 12 0 12-8m0 0a2.6 2.6 0 1 0-.01 0",
  repo:"M5 3h14v18H5q-2 0-2-2V5q0-2 2-2Zm-2 16q0-2 2-2h14M8 4v7l2.5-2 2.5 2V4",
  swap:"M3 7h17l-4-4m5 14H4l4 4",
  shield:"M12 2 3.5 6v5c0 6 4 9 8.5 11 4.5-2 8.5-5 8.5-11V6ZM8 12l3 3 5-6",
  search:"M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0Zm-2 5 6 6",
  filter:"M3 5h18l-7 8v6l-4 2v-8Z",star:"m12 2 3 6.5 7 1-5 5 1 7-6-3.5-6 3.5 1-7-5-5 7-1Z",
  wrap:"M3 5h17M3 11h14a4 4 0 0 1 0 8h-6m3-3-3 3 3 3M3 18h4",
  left:"m14 6-6 6 6 6",right:"m10 6 6 6-6 6",up:"m6 15 6-6 6 6",down:"m6 9 6 6 6-6",
  x:"m6 6 12 12M18 6 6 18",check:"m4 12 5 5 11-11",
  copy:"M8 8h13v13H8zM4 15H3V3h12v1",dot:"M8 12a4 4 0 1 0 8 0 4 4 0 1 0-8 0M2 12h6m8 0h6"
};
function el(tag, cls, text) {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  if (text != null) node.textContent = text;
  return node;
}
function icon(name) {
  const ns = "http://www.w3.org/2000/svg";
  const svg = document.createElementNS(ns,"svg"), path = document.createElementNS(ns,"path");
  svg.setAttribute("viewBox","0 0 24 24"); svg.setAttribute("aria-hidden","true");
  path.setAttribute("d",paths[name]);
  svg.append(path);
  return svg;
}
for (const node of all("[data-icon]")) {
  node.prepend(icon(node.dataset.icon));
  if (node.title) node.ariaLabel = node.title;
}
function button(label, action, cls) {
  const node = el("button",cls,label);
  node.onclick = action;
  return node;
}
const pressed = (node,value) => node.setAttribute("aria-pressed",String(value));
const short = hash => hash.slice(0,8);
const store = (key,value) => localStorage.setItem("review."+key,JSON.stringify(value));
function load(key, fallback) {
  try { return JSON.parse(localStorage.getItem("review."+key)) ?? fallback; } catch { return fallback; }
}
let timer;
function toast(message) {
  clearTimeout(timer);
  $("#toast").textContent=message; $("#toast").hidden=false;
  timer=setTimeout(()=>$("#toast").hidden=true,2900);
}
function blank(box,text,kind,action) {
  box.hidden=false;
  box.replaceChildren();
  if (kind) box.append(icon(kind));
  box.append(el("span","",text));
  if (action) box.append(button(action[0],action[1]));
}
function hint(box,text) { box.replaceChildren(el("div","empty",text)); }

const web=window.chrome.webview;
const visibility=load("visibility",{});
let sequence=0;
const jobs=new Map();
function read(action,params,done,fail=toast,files) {
  const id=++sequence;
  jobs.set(action,{id,done,fail});
  const message={action,id,repo:project?.path,...params};
  if(action==="summary" || (action==="files" && params.scope==="work"))message.visibility=visibility[message.repo];
  if(files)web.postMessageWithAdditionalObjects(message,files);
  else web.postMessage(message);
}
web.addEventListener("message",({data})=>{
  if(data.openProject){openWorkspace(data.openProject);return;}
  if(data.workspaceChanged){
    clearTimeout(changeTimer);
    changeTimer=setTimeout(()=>{
      if(mode==="work" && !jobs.has("files") && !$("#content").hidden)
        reloadWorkspace($("#showHidden").getAttribute("aria-pressed")==="true",file,true);
    },450);
    return;
  }
  for (const [action,job] of jobs) {
    if (job.id!==data.id) continue;
    jobs.delete(action);
    if (data.error) job.fail(data.error);
    else job.done(data.data);
    return;
  }
});

let repos=[], roots=[], project=null, refs, mode="work", target, base;
let dirtyOnly=false, pins=new Set(load("pins",[])), merge=load("merge",true);
const collapsed=new Set(load("collapsed",[]));
const filteredCollapsed=new Set();
let commits=[], chosenCommit, more, files=[], file, patch, readFiles=new Set(), unread=false;
const sessions=new Map();
let period, markKey, changeTimer, restored=0, watching=false, marks={};
let restore, shownFiles=[], fileIndex=0, activeRow;
let followLatest=true;
let split=load("split",false), wrap=load("wrap",false);
let picked, branchRows=[], branchIndex=0, logTimer;
const narrow=()=>innerWidth<990;
document.body.classList.toggle("compact",narrow());
function section(label,n) {
  const row=el("h4","",label);
  row.append(el("span","",n));
  return row;
}
function renderRepos() {
  const term=$("#repoQuery").value.trim().toLowerCase().replaceAll("/","\\");
  const visible=repos.filter(item=>(!dirtyOnly || item.changes>0) && [item.path,item.branch].some(v=>v?.toLowerCase().includes(term)));
  const list=$("#repoList");
  list.replaceChildren();
  const soloRoots=new Set(roots.filter(root=>{
    const group=repos.filter(r=>r.root===root);
    return group.length===1 && group[0].path.toLowerCase()===root.toLowerCase();
  }));
  function group(label,items) {
    if (!items.length && (label==="收藏" || term || dirtyOnly)) return;
    const section=el("div","repoGroup");
    const bar=el("div","groupBar");
    const name=label.split("\\").at(-1)||label;
    const solo=soloRoots.has(label);
    const state=term||dirtyOnly?filteredCollapsed:collapsed;
    const folded=!solo && state.has(label);
    const toggle=button("",()=>{
      if (folded) state.delete(label);
      else state.add(label);
      if (state===collapsed) store("collapsed",[...collapsed]);
      renderRepos();
    },"groupToggle");
    toggle.title=label;
    toggle.setAttribute("aria-expanded",String(!folded));
    toggle.append(icon(folded?"right":"down"),el("b","clip",name),el("span","",items.length));
    bar.append(toggle);
    const remove=button("",e=>{
      e.stopPropagation();
      scan({remove:label});
    },"removeRoot");
    remove.title=remove.ariaLabel="从审阅列表移除，保留原文件夹";
    remove.append(icon("x"));
    if(label!=="收藏")bar.append(remove);
    if(!solo)section.append(bar);
    section.dataset.root=label;
    list.append(section);
    if(folded)return;
    for (const item of items) {
      const pinned=pins.has(item.path);
      const row=el("div","repo"+(project===item?" active":"")+(pinned?" star":""));
      row.title=item.path; row.tabIndex=0; row.setAttribute("role","button");
      row.onclick=()=>chooseProject(item);
      row.onkeydown=e=>{if(e.key==="Enter" && e.target===row) row.click();};
      const info=el("div");
      info.append(el("span","",item.name));
      if(item.location)info.append(el("small","location",item.location));
      info.append(el("small","currentBranch",item.branch??"…"));
      const pin=button("",e=>{
        e.stopPropagation();
        if(pinned)pins.delete(item.path);else pins.add(item.path);
        store("pins",[...pins]);renderRepos();
      },"pin");
      pin.append(icon("star"));pin.title=pin.ariaLabel=pinned?"取消收藏":"收藏仓库";
      row.append(icon(pinned?"star":"repo"),info,pin);
      const count=el("b","badge",item.changes);
      count.hidden=!item.changes;row.append(count);
      item.row=row;
      if(solo){row.classList.add("solo");row.append(remove);}
      section.append(row);
    }
  }
  const pinned=visible.filter(r=>pins.has(r.path));
  group("收藏",pinned.filter(r=>!soloRoots.has(r.root)));
  for(const item of pinned)if(soloRoots.has(item.root))group(item.root,[item]);
  for(const root of roots){
    const items=visible.filter(r=>r.root===root&&!pins.has(r.path));
    if(items.length || !soloRoots.has(root))group(root,items);
  }
  if (roots.length && !list.childElementCount) hint(list,dirtyOnly?"没有符合条件的改动":"未找到仓库");
  $("#repoCount").textContent=repos.length+" 个仓库";
  $("#dirtyOnly b").textContent=repos.filter(r=>r.changes>0).length;
}
function summaries(queue) {
  const item=queue.shift();
  if(!item)return;
  const update=({branch,changes})=>{
    item.branch=branch||"HEAD";item.changes=changes;
    if(project===item)$("#changeCount").textContent=changes||"";
    if (dirtyOnly || $("#repoQuery").value) renderRepos();
    else {
      if(item.row?.isConnected){
        const badge=item.row.querySelector(".badge");
        badge.textContent=changes;badge.hidden=!changes;
        item.row.querySelector(".currentBranch").textContent=item.branch;
      }
      $("#dirtyOnly b").textContent=repos.filter(r=>r.changes>0).length;
    }
    summaries(queue);
  };
  read("summary",{repo:item.path},update,()=>update({branch:"读取失败",changes:null}));
}
function openWorkspace(request,scanned=false) {
  const [path,start,end]=request.split("\n");
  const item=repos.find(r=>r.path.toLowerCase()===path.toLowerCase());
  if(!item){
    if(!scanned)return scan({openProject:request});
    renderRepos();
    toast("未找到该项目，请刷新空庭的文件索引");
    if(!project)blank($("#status"),"项目不在当前审阅目录中","repo",["添加目录",()=>scan({pick:true})]);
    return;
  }
  if($("#picker").open)$("#picker").close();
  $("#repoQuery").value="";dirtyOnly=false;pressed($("#dirtyOnly"),false);
  collapsed.delete(pins.has(item.path)?"收藏":item.root);
  period=Number(start)>0 && Number(end)>=Number(start) ? {since:Number(start),until:Number(end)} : null;
  chooseProject(item,true,true);
}
function scan(options={},files) {
  $("#scan").disabled=true;
  $("#addRoot").disabled=true;
  if(!repos.length)hint($("#repoList"),"正在扫描…");
  read("scan",options,data=>{
    $("#scan").disabled=$("#addRoot").disabled=false;
    if(data.cancelled){renderRepos();return;}
    jobs.delete("summary");
    roots=data.roots;repos=data.repos;
    const added=data.added[0];
    if(added){
      $("#repoQuery").value="";dirtyOnly=false;pressed($("#dirtyOnly"),false);
      for(const root of data.added)collapsed.delete(root);
      store("collapsed",[...collapsed]);
    }
    for (const r of repos) {
      const same=repos.filter(x=>x.name.toLowerCase()===r.name.toLowerCase());
      if(same.length<2)continue;
      const parts=r.path.split("\\").slice(0,-1);
      let size=1;
      while(size<parts.length && same.some(x=>x!==r && x.path.split("\\").slice(-size-1,-1).join("\\")===parts.slice(-size).join("\\")))size++;
      r.location=parts.slice(-size).join(" / ");
    }
    if(data.missing.length)toast("目录不可用 · "+data.missing.join("、"));
    const requested=data.openProject||options.openProject;
    if(requested && data.gitInstalled){
      openWorkspace(requested,true);
      summaries(repos.slice());
      return;
    }
    const path=project?.path||load("last","");
    const imported=added&&repos.find(r=>r.root.toLowerCase()===added.toLowerCase());
    const item=imported||repos.find(r=>r.path===path)||repos[0];
    if(!item || !data.gitInstalled) {
      jobs.delete("refs");jobs.delete("sync");
      resetReview();project=null;refs=null;
      if(!data.gitInstalled)for(const repo of repos)repo.branch="未找到 Git";
      renderRepos();$("#content").hidden=true;
      $("#projectName").textContent="Git 审阅";$("#projectName").title="";$("#changeCount").textContent="";
      syncLabel("none","","未选择项目");$("#sync").disabled=true;
      if(!data.gitInstalled)blank($("#status"),"未找到 Git，请安装 Git for Windows 后重新打开审阅。","repo");
      else if(!roots.length)blank($("#status"),"拖入 Git 仓库或包含多个仓库的文件夹","folder",["添加目录",()=>scan({pick:true})]);
      else blank($("#status"),"未找到 Git 仓库","repo",["重新扫描",()=>scan()]);
      return;
    }
    chooseProject(item);
    if(added) {
      all(".repoGroup").find(g=>g.dataset.root.toLowerCase()===added.toLowerCase())?.scrollIntoView({block:"nearest"});
      toast(imported?"已加入顶级目录":"已添加目录，暂未找到 Git 仓库");
    }
    summaries([item,...repos.filter(r=>r!==item)]);
  },error=>{
    $("#scan").disabled=$("#addRoot").disabled=false;
    if(repos.length)toast(error);
    else blank($("#status"),error,"repo",["重试",()=>scan()]);
  },files);
}
function chooseProject(item,refresh=false,workspace=false) {
  if(!workspace && item.path!==project?.path)period=null;
  if(project && refs && !$("#content").hidden) sessions.set(project.path,{
    mode, target, base, commit:chosenCommit===commits[0]?null:chosenCommit?.hash, query:$("#logQuery").value,
    file:file?.path, group:file?.group, merge, followLatest
  });
  const saved=sessions.get(item.path);
  project=item;store("last",item.path);
  if(narrow())document.body.classList.add("compact");
  renderRepos();
  $("#repoList .active")?.scrollIntoView({block:"nearest"});
  $("#projectName").textContent=item.name+(item.location?" · "+item.location:"");
  $("#projectName").title=item.path;
  $("#changeCount").textContent=item.changes||"";
  $("#content").hidden=true;
  jobs.delete("sync");
  syncLabel("busy","读取中","正在读取本地记录");
  blank($("#status"),"正在读取分支…","branch");
  resetReview();
  read("refs",{},data=>{
    followLatest=period ? false : saved?.followLatest??true;
    applyRefs(data,workspace && period ? null : saved?.target,saved?.base);
    if(saved)merge=saved.merge;
    item.branch=refs.current||"HEAD";
    renderRepos();
    $("#status").hidden=true;$("#content").hidden=false;
    switchMode(workspace ? (period && refs.head?"commit":"work") : saved?.mode || (refs.head?"commit":"work"),refresh?null:saved);
    if(refresh && !jobs.has("summary")) summaries([item]);
    syncRemote();
  },msg=>{
    syncLabel("error","重试",msg);
    blank($("#status"),msg,"repo",["重新读取",()=>chooseProject(item,true)]);
  });
}

function applyRefs(data,previousTarget,previousBase) {
  refs=data;
  const local={name:data.current||"HEAD",hash:data.head,remote:false};
  if(!data.current && data.head)refs.branches.unshift(local);
  const previous=branch=>refs.branches.find(b=>b.name===branch?.name&&b.remote===branch.remote);
  const remote=refs.branches.find(b=>b.remote&&b.name===refs.upstream);
  target=followLatest ? (remote && (refs.remoteAhead || !local.hash) ? remote : local) : previous(previousTarget)||local;
  base=previous(previousBase)||refs.branches.find(b=>b.name===data.defaultBase)||local;
  if(followLatest && target.remote && base.name===target.name)base=local;
}
function syncLabel(state,text,title) {
  const btn=$("#sync");
  btn.dataset.state=state;btn.title=btn.ariaLabel=title;
  btn.disabled=state==="busy";
  btn.querySelector("span").textContent=text;
}
function syncRemote() {
  syncLabel("busy","同步中","正在获取此项目的远端记录");
  const fail=error=>syncLabel("error","同步失败",error+" · 显示本机已有记录，点击重试");
  read("sync",{},result=>{
    if(!result.total) return syncLabel("none","无远端","当前项目未配置远端，点击重新检查");
    if(!result.updated) return fail(result.error||"无法连接远端");
    read("refs",{},data=>{
      const oldTarget=target,oldBase=base;
      applyRefs(data,oldTarget,oldBase);
      if($("#picker").open)renderBranches();
      if(mode!=="work" && (oldTarget.hash!==target.hash || (mode==="compare"&&base.hash!==oldBase.hash))){
        const keep=chosenCommit&&chosenCommit!==commits[0];
        switchMode(mode,{query:$("#logQuery").value,commit:keep?chosenCommit.hash:null,file:keep?file?.path:null,group:file?.group});
      } else if(mode!=="compare")context();
      if(result.failed)syncLabel("error","同步 "+result.updated+"/"+result.total,result.error+" · 点击重试");
      else syncLabel("ok","已同步 "+new Date().toTimeString().slice(0,5),"远端已更新到审阅缓存 · 点击重新同步");
    },fail);
  },fail);
}
$("#sync").onclick=()=>{
  if(!project)return;
  if($("#content").hidden)chooseProject(project,true);
  else syncRemote();
};
$("#scan").onclick=()=>scan();
$("#addRoot").onclick=()=>scan({pick:true});
document.addEventListener("dragover",e=>{
  if(!e.dataTransfer.types.includes("Files"))return;
  e.preventDefault();
  e.dataTransfer.dropEffect="copy";
  $("#dropHint").hidden=false;
});
document.addEventListener("dragleave",e=>{
  if(!e.relatedTarget)$("#dropHint").hidden=true;
});
document.addEventListener("drop",e=>{
  e.preventDefault();
  $("#dropHint").hidden=true;
  const files=[...e.dataTransfer.files];
  if(files.length&&web.postMessageWithAdditionalObjects)scan({drop:true},files);
  else toast("请点左上角的 + 选择文件夹");
});
$("#refresh").onclick=()=>project?chooseProject(project,true):scan();
$("#folder").onclick=()=>{if(project)read("folder",{},()=>{});};
$("#repoQuery").oninput=()=>{filteredCollapsed.clear();renderRepos();};
$("#repoQuery").onkeydown=e=>{ if(e.key==="Enter")$("#repoList .repo")?.click(); };
$("#dirtyOnly").onclick=()=>{dirtyOnly=!dirtyOnly;pressed($("#dirtyOnly"),dirtyOnly);renderRepos();};
$("#sidebar").onclick=()=>document.body.classList.toggle("compact");
$("main").addEventListener("pointerdown",e=>{if(narrow()&&!e.target.closest("#sidebar"))document.body.classList.add("compact");});


function clearPatch(message) {
  jobs.delete("patch");
  patch=null;
  DiffView.clear();
  $("#tools").hidden=$("#fileBar").hidden=true;
  blank($("#diffStatus"),message,"dot");
}
function resetFiles() {
  jobs.delete("files");file=null;files=[];readFiles=new Set();shownFiles=[];activeRow=null;
  unread=false;pressed($("#unread"),false);
  $("#fileQuery").value="";$("#filterRow").hidden=true;
  $("#showHidden").hidden=true;
  $("#resumed").hidden=true;
  $("#fileCount").textContent="";$("#totals").replaceChildren();$("#progress").hidden=true;
  hint($("#files"),"读取中…");
  clearPatch("正在读取改动…");
}
function resetReview() {
  clearTimeout(changeTimer);
  if(watching)watchFiles([]);
  jobs.delete("history");clearTimeout(logTimer);
  chosenCommit=null;commits=[];$("#commitInfo").hidden=true;
  resetFiles();
}
function drawBranch(id,item) {
  const b=$(id);
  b.title=item.name+(item.hash?"  ·  "+short(item.hash):"");
  b.replaceChildren(icon("branch"),el("span","",item.name));
  b.disabled=mode==="work";
  if(!b.disabled)b.append(icon("down"));
}
function context() {
  $("#period").hidden=!period || mode==="compare";
  if(period){
    const stamp=value=>new Date(value*1000).toLocaleString("zh-CN",{month:"numeric",day:"numeric",hour:"2-digit",minute:"2-digit",second:"2-digit",hour12:false});
    $("#period strong").textContent="本轮 · "+stamp(period.since)+" — "+stamp(period.until);
  }
  for(const node of all("[data-mode]"))pressed(node,node.dataset.mode===mode);
  $("#history").hidden=mode!=="commit";
  $("#baseRow").hidden=$("#merge").hidden=mode!=="compare";
  drawBranch("#target",mode==="work"?{name:refs.current||"HEAD",hash:refs.head}:target);
  drawBranch("#base",base);
  const other=refs.branches.find(b=>b.remote?target.name===refs.current&&b.name===refs.upstream:
      target.name===refs.upstream&&b.name===refs.current);
  const link=$("#counterpart");
  link.hidden=mode!=="commit"||!other;
  if(!link.hidden) {
    link.textContent=other.remote?"看远端":"看本地";
    link.title=other.name+" · "+short(other.hash);
    link.onclick=()=>{
      if(base.name===other.name)base=target;
      target=other;followLatest=false;switchMode("commit");
    };
  }
  contextHint();
  $("#merge").replaceChildren(merge?"从共同祖先":"直接对比",icon("swap"));
}
function contextHint() {
  const query=$("#logQuery").value.trim().toLowerCase();
  const exact=commits.length===1 && query.length>=7 && commits[0].hash.startsWith(query);
  $("#contextHint").textContent=mode==="work"?"当前工作区":mode==="compare"?"":period?"本轮同期提交":exact?"按提交号定位 · 全仓库":target.remote?"远端分支":"本地分支";
}
$("#endPeriod").onclick=()=>{
  period=null;
  if(mode==="commit")switchMode("commit");
  else context();
};
function switchMode(next,saved=null) {
  if (!refs || $("#content").hidden) return;
  restore=saved;
  mode=next;resetReview();context();
  $("#logQuery").value=saved?.query||"";
  if(mode==="commit")loadHistory();
  else if(mode==="compare"&&(!base.hash||!target.hash))emptyFiles("仓库还没有提交");
  else loadFiles();
}
for(const node of all("[data-mode]"))node.onclick=()=>switchMode(node.dataset.mode);
$("#merge").onclick=()=>{merge=!merge;store("merge",merge);switchMode("compare");};
$("#swap").onclick=()=>{[base,target]=[target,base];followLatest=false;switchMode("compare");};
function openPicker(which) {
  picked=which;$("#branchQuery").value="";
  $("#picker").showModal();$("#branchQuery").focus();renderBranches();
}
function renderBranches() {
  const q=$("#branchQuery").value.toLowerCase().trim();
  const list=$("#branchList"),current=picked==="base"?base:target;
  list.replaceChildren();branchRows=[];branchIndex=0;
  for(const remote of [false,true]) {
    const subset=refs.branches.filter(b=>b.remote===remote && b.name.toLowerCase().includes(q));
    if(!subset.length)continue;
    list.append(section(remote?"远端分支":"本地分支",subset.length));
    for(const b of subset) {
      const row=button("",()=>{
        $("#picker").close();
        if(picked==="base")base=b;
        else {
          target=b;followLatest=false;
          if(mode==="commit"&&base.name===target.name)base=refs.branches.find(r=>r.name!==b.name)||b;
        }
        switchMode(mode);
      },"branchOpt");
      row.title=b.name;
      const active=b.name===current.name && b.remote===current.remote;
      row.setAttribute("aria-selected",active);
      if(active)branchIndex=branchRows.length;
      row.append(icon(active?"check":"branch"),el("span","",b.name));
      if(!b.remote&&b.name===refs.current)row.append(el("small","","当前"));
      row.append(el("code","",short(b.hash)));
      list.append(row);branchRows.push(row);
    }
  }
  if(!branchRows.length)hint(list,"没有匹配的分支");
  else focusBranch();
}
function focusBranch() {
  branchRows.forEach((r,i)=>r.classList.toggle("active",i===branchIndex));
  branchRows[branchIndex]?.scrollIntoView({block:"nearest"});
}
$("#base").onclick=()=>openPicker("base");
$("#target").onclick=()=>openPicker("target");
$("#branchQuery").oninput=renderBranches;
$("#branchQuery").onkeydown=e=>{
  if(!branchRows.length||e.isComposing)return;
  if(e.key==="Enter")branchRows[branchIndex].click();
  if(["ArrowUp","ArrowDown"].includes(e.key)){
    e.preventDefault();
    branchIndex=(branchIndex+(e.key==="ArrowUp"?-1:1)+branchRows.length)%branchRows.length;focusBranch();
  }
};
$("#picker").onclick=e=>{if(e.target===$("#picker")&&!e.target.matches(":hover"))e.target.close();};

function loadHistory(append=false) {
  if(!append) {
    resetReview();hint($("#commits"),"正在读取提交…");
  }
  read("history",{rev:target.hash,skip:commits.length,query:$("#logQuery").value.trim(),...period},data=>{
    commits.push(...data.commits);more=data.more;
    contextHint();
    if(!commits.length) {
      const message=period&&!$("#logQuery").value.trim()?"该分支在本轮期间没有提交":"没有匹配的提交";
      hint($("#commits"),message);emptyFiles(message,period?["查看当前工作区",()=>switchMode("work")]:null);return;
    }
    renderHistory();
    if(!append){
      $("#commits").scrollTop=0;
      selectCommit(commits.find(c=>c.hash===restore?.commit)||commits[0]);
      $("#commits .active")?.scrollIntoView({block:"nearest"});
    }
  },error=>{hint($("#commits"),error);emptyFiles(error);});
}
function renderHistory() {
  const list=$("#commits");
  const rows=commits.map(commit=>{
    const row=button("",()=>selectCommit(commit),"commit"+(chosenCommit===commit?" active":""));
    row.title=commit.subject+"\n"+commit.author+" · "+commit.date;
    const box=el("div"),sub=el("small");
    sub.append(el("code","",short(commit.hash)),el("span","clip",commit.author),commit.date.slice(0,10));
    box.append(el("strong","",commit.subject||"无标题"),sub);row.append(box);
    return row;
  });
  if(more)rows.push(button("加载更多提交",e=>{e.target.disabled=true;loadHistory(true);},"more"));
  list.replaceChildren(...rows);
}
function selectCommit(commit) {
  chosenCommit=commit;
  all(".commit").forEach((r,i)=>r.classList.toggle("active",commits[i]===commit));
  const info=$("#commitInfo"),details=el("div");
  const copy=button(short(commit.hash),async()=>{
    try {await navigator.clipboard.writeText(commit.hash);toast("已复制完整提交号");}
    catch {toast("无法访问剪贴板");}
  });
  copy.title="复制提交号 · "+commit.hash;copy.append(icon("copy"));
  details.append(copy,el("span","clip",commit.author),el("span","",commit.date.slice(0,16).replace("T"," ")));
  if(commit.parents.length>1)details.append(el("span","clip","对比第一父提交"));
  const title=el("strong","",commit.subject||"无标题");
  title.title=commit.subject;
  info.replaceChildren(title,details);info.hidden=false;
  resetFiles();loadFiles();
}
$("#logQuery").oninput=()=>{
  clearTimeout(logTimer);
  logTimer=setTimeout(()=>loadHistory(),240);
};
function revision() {
  return {scope:mode,rev:mode==="commit"?chosenCommit.hash:target.hash,base:base.hash,merge};
}
const labels={unstaged:"未暂存",staged:"已暂存",untracked:"未跟踪"};
function stats(add,del) {
  const node=el("span","stats");
  if(add!=null && del!=null)node.append(el("em","", "+"+add),el("i","", "−"+del));
  return node;
}
function emptyFiles(message,action) {
  $("#files").replaceChildren();
  $("#fileCount").textContent="0";
  blank($("#diffStatus"),message,"dot",action);
}
function loadFiles(includeHidden=false,keepUnread=false) {
  const range=revision();
  const branch=b=>[b.remote,b.name];
  const scope=mode==="commit"?range.rev:mode==="compare"?[branch(base),branch(target),merge]:refs.current||"HEAD";
  markKey="seen."+JSON.stringify([project.path,mode,scope]);
  marks=load(markKey,{});
  const reviewed=mode==="work"?Object.keys(marks):[];
  read("files",{...range,includeHidden,reviewed},data=>{
    files=data.files;
    readFiles.clear();
    for (const f of files) {
      f.key=f.group+"/"+f.path;
      f.changed=marks[f.key]!=null && marks[f.key]!==version(f);
      if(marks[f.key]!=null && !f.changed)readFiles.add(f.key);
    }
    restored=readFiles.size;
    if(mode==="work")watchFiles(files);
    if(mode==="commit" && data.body) {
      const details=el("details");
      details.append(el("summary","","提交说明"),el("p","",data.body));
      $("#commitInfo").append(details);
    }
    if(mode==="work"){
      const toggle=$("#showHidden");
      toggle.hidden=!data.hidden;
      pressed(toggle,includeHidden);
      toggle.textContent=includeHidden?"收起 "+data.hidden+" 项":"已隐藏 "+data.hidden+" 项";
      toggle.title=includeHidden?"恢复默认过滤":"临时显示自动过滤和手动隐藏的文件";
      project.changes=data.changes;
      $("#changeCount").textContent=project.changes||"";
      renderRepos();
    }
    if(mode==="compare")$("#contextHint").textContent=data.from?short(data.from)+" → "+short(target.hash):"";
    if(!files.length) {
      if(mode==="work" && data.hidden)emptyFiles("已隐藏 "+data.hidden+" 项改动",["临时显示全部",()=>$("#showHidden").click()]);
      else if(mode==="work")emptyFiles("工作区干净",["查看最近提交",()=>switchMode("commit")]);
      else if(mode==="compare")emptyFiles(merge?"目标分支自共同祖先以来没有改动":"两个版本的内容相同",
        [merge?"切换为直接对比":"选择其他分支",()=>merge?$("#merge").click():openPicker("target")]);
      else emptyFiles("这次提交没有文件变更");
      return;
    }
    const sum=key=>files.reduce((n,f)=>n+(f[key]||0),0);
    $("#totals").replaceChildren();
    if(files.some(f=>f.added!=null))$("#totals").append(stats(sum("added"),sum("removed")));
    $("#totals").title="已跟踪文本文件的增删行数";
    $("#files").scrollTop=0;
    unread=keepUnread && readFiles.size<files.length;
    const next=visibleFiles().find(f=>f.path===restore?.file && f.group===restore.group)
      ||files.find(f=>f.changed)||files.find(f=>!readFiles.has(f.key))||files[0];
    restore=null;
    renderFiles();
    selectFile(next);
  },msg=>emptyFiles(msg,["重试",()=>loadFiles(includeHidden)]));
}
function version(f) {
  return JSON.stringify([f.oldPath,f.version,f.content]);
}
function watchFiles(items) {
  const paths=items.filter(f=>marks[f.key]!=null).map(f=>f.path);
  if(!paths.length&&!watching)return;
  watching=paths.length>0;
  web.postMessage({action:"watch",repo:watching?project.path:"",paths});
}
function reloadWorkspace(expand,next,auto=false) {
  restore={file:next?.path,group:next?.group};
  const keep=auto && unread;
  resetFiles();
  loadFiles(expand,keep);
}
$("#showHidden").onclick=()=>reloadWorkspace($("#showHidden").getAttribute("aria-pressed")!=="true",file);
$("#fileVisibility").onclick=()=>{
  const prefs=visibility[project.path] ??= {};
  prefs[file.path]=file.hidden;
  store("visibility",visibility);
  const i=shownFiles.indexOf(file);
  reloadWorkspace(false,file.hidden?file:shownFiles[i+1]||shownFiles[i-1]);
};
function visibleFiles() {
  const term=$("#fileQuery").value.trim().toLowerCase();
  return files.filter(f=>(!unread||!readFiles.has(f.key)) && (f.path+" "+f.oldPath).toLowerCase().includes(term));
}
function appendFiles(end=fileIndex+120) {
  const nodes=[];
  for(;fileIndex<Math.min(end,shownFiles.length);fileIndex++) {
    const f=shownFiles[fileIndex];
    if(mode==="work"&&f.group!==shownFiles[fileIndex-1]?.group) {
      nodes.push(section(labels[f.group],shownFiles.filter(x=>x.group===f.group).length));
    }
    const seen=readFiles.has(f.key);
    const row=button("",()=>selectFile(f),"file"+(f===file?" active":"")+(seen?" seen":""));
    f.row=row;
    if(f===file)activeRow=row;
    row.title=f.oldPath?f.oldPath+" → "+f.path:f.path;
    const info=el("div"),parts=f.path.split("/");
    info.append(el("span","fileName",parts.pop()));
    if(f.oldPath||parts.length)info.append(el("small","parent",f.oldPath?"原 "+f.oldPath:parts.join("/")));
    row.append(el("span","status "+(seen?"seen":f.status),seen?"✓":f.status),info,stats(f.added,f.removed));
    if(f.changed)row.append(el("small","changed","已变更"));
    else if(f.hidden)row.append(el("small","hiddenMark","已隐藏"));
    nodes.push(row);
  }
  $("#files").append(...nodes);
}
$("#files").onscroll=({target:list})=>{
  if(list.scrollTop+list.clientHeight>list.scrollHeight-450&&fileIndex<shownFiles.length)appendFiles();
};
function renderFiles() {
  const list=$("#files");
  const y=list.scrollTop;
  shownFiles=visibleFiles();
  fileIndex=0;activeRow=null;
  list.replaceChildren();
  appendFiles(Math.max(120,shownFiles.indexOf(file)+40));
  list.scrollTop=y;
  if(!shownFiles.length)hint(list,unread&&readFiles.size===files.length?"已全部审阅":"没有匹配的文件");
  $("#fileCount").textContent=shownFiles.length===files.length?files.length:shownFiles.length+" / "+files.length;
  $("#progress").hidden=!files.length;
  $("#progress span").textContent="已阅 "+readFiles.size+" / "+files.length;
  $("#progress i").style.width=(files.length?readFiles.size*100/files.length:0)+"%";
  const changed=files.filter(f=>f.changed);
  const recap=$("#resumed");
  recap.hidden=!changed.length&&!restored;
  recap.disabled=!changed.length;
  recap.textContent=changed.length?"已阅后变更 "+changed.length+" 项 · 查看":"上次已阅 "+restored+" 项";
  recap.onclick=()=>{
    $("#fileQuery").value="";
    renderFiles();
    selectFile(changed[0]);
  };
  pressed($("#read"),readFiles.has(file?.key));
  pressed($("#unread"),unread);
}


function selectFile(next) {
  const index=shownFiles.indexOf(next);
  if(index>=fileIndex)appendFiles(index+120);
  activeRow?.classList.remove("active");
  file=next;activeRow=file.row;
  activeRow.classList.add("active");
  activeRow.scrollIntoView({block:"nearest"});
  pressed($("#read"),readFiles.has(file.key));
  clearPatch("读取文件差异…");
  $("#fileBar").hidden=false;
  const show=$("#fileVisibility");
  show.hidden=mode!=="work"||file.group==="staged"||file.status==="U";
  show.textContent=file.hidden?"恢复显示":"隐藏";
  show.title=file.hidden?"在此项目的工作区显示该文件":"在此项目中隐藏该文件，已暂存的改动始终显示";
  $("#filename").textContent=next.oldPath?next.oldPath+" → "+next.path:next.path;
  $("#filename").title=$("#filename").textContent;
  read("patch",{...revision(),path:next.path,oldPath:next.oldPath,group:next.group},data=>{
    next.content=data.content;
    if(readFiles.has(next.key) && marks[next.key]!==version(next)) {
      readFiles.delete(next.key);
      next.changed=true;
      renderFiles();
    }
    patch=data;renderDiff();
  },msg=>blank($("#diffStatus"),msg,"dot",["重试",()=>selectFile(next)]));
}
function renderDiff() {
  if(!patch)return;
  $("#tools").hidden=false;
  $("#diffStatus").hidden=true;
  pressed($("#wrap"),wrap);pressed($("#unified"),!split);pressed($("#split"),split);
  DiffView.render({...patch,path:file.path,status:file.status,split,wrap});
  if(!$("#findBar").hidden)searchDiff();
}
function moveFile(delta) {
  const items=visibleFiles(),i=items.indexOf(file);
  if(!items.length)return;
  selectFile(items[(i+delta+items.length)%items.length]);
}
function filterFiles() {
  renderFiles();
  if(shownFiles.length&&!shownFiles.includes(file))selectFile(shownFiles[0]);
}
$("#fileSearch").onclick=()=>{
  const row=$("#filterRow");
  row.hidden=!row.hidden;
  if(row.hidden){$("#fileQuery").value="";filterFiles();}
  else $("#fileQuery").focus();
};
$("#fileQuery").oninput=filterFiles;
$("#unread").onclick=()=>{unread=!unread;filterFiles();};
$("#read").onclick=()=>{
  if (!file || !patch)return;
  if(readFiles.has(file.key)){
    readFiles.delete(file.key);
    delete marks[file.key];
  } else {
    if(file.content==null)return toast("暂时无法校验文件，请刷新后再试");
    readFiles.add(file.key);
    file.changed=false;
    marks[file.key]=version(file);
  }
  try { store(markKey,marks); }
  catch { toast("本地存储空间不足，未能保存已阅进度"); }
  if(mode==="work")watchFiles(files);
  filterFiles();
};
$("#prevFile").onclick=()=>moveFile(-1);
$("#nextFile").onclick=()=>moveFile(1);
$("#prevHunk").onclick=()=>DiffView.hunk(-1);
$("#nextHunk").onclick=()=>DiffView.hunk(1);
$("#wrap").onclick=()=>{wrap=!wrap;store("wrap",wrap);renderDiff();};
$("#split").onclick=()=>{split=true;store("split",true);renderDiff();};
$("#unified").onclick=()=>{split=false;store("split",false);renderDiff();};
function searchDiff(direction=0) {
  const {index,count}=direction?DiffView.step(direction):DiffView.find($("#findQuery").value);
  $("#hits").textContent=index+"/"+count;
}
$("#openFind").onclick=()=>{
  $("#openFind").hidden=true;$("#findBar").hidden=false;
  $("#findQuery").focus();$("#findQuery").select();searchDiff();
};
$("#closeFind").onclick=()=>{
  $("#findBar").hidden=true;$("#openFind").hidden=false;
  $("#findQuery").value="";if(patch)searchDiff();
};
$("#findQuery").oninput=()=>searchDiff();
$("#findQuery").onkeydown=e=>{if(e.key==="Enter"&&!e.isComposing)searchDiff(e.shiftKey?-1:1);};
$("#prevMatch").onclick=()=>searchDiff(-1);
$("#nextMatch").onclick=()=>searchDiff(1);
document.addEventListener("keydown",e=>{
  if(e.isComposing||$("#picker").open)return;
  const key=e.key.toLowerCase();
  if(e.ctrlKey&&key==="k"){
    document.body.classList.remove("compact");$("#repoQuery").focus();$("#repoQuery").select();
  } else if(e.ctrlKey&&key==="f"&&patch)$("#openFind").click();
  else if(key==="f5")$("#refresh").click();
  else if(e.altKey&&["arrowup","arrowdown"].includes(key))moveFile(key==="arrowup"?-1:1);
  else if(e.ctrlKey&&key==="enter"&&file)$("#read").click();
  else if(key==="escape"){
    if(!$("#findBar").hidden)$("#closeFind").click();
    else if(!$("#filterRow").hidden)$("#fileSearch").click();
    else if(e.target===$("#repoQuery")){$("#repoQuery").value="";renderRepos();e.target.blur();}
    else if(narrow())document.body.classList.add("compact");
  } else return;
  e.preventDefault();
});
scan();

