"use strict";
const api = window.chrome && window.chrome.webview;
let mobilePort;
const byId = id => document.getElementById(id);
const all = selector => Array.from(document.querySelectorAll(selector));
const pages = {home:"Dashboard", configs:"Servers", feeds:"Subscriptions", logs:"Diagnostics", settings:"Settings"};
let state = null, count = 90, previousView, itemsKey, groupsKey, feedKey, networkKey, editId, onConfirm;
let editingFeed = null, feedPending = false, previousScope, bypassKey;
let bypassCatalog=[], appListLoaded=false, appListLoading=false, appListError="";
let bypassServices=false;
const send = (action, values = {}) => {
  const message = {action,...values};
  if (api) api.postMessage(message);
  else if (mobilePort) mobilePort.postMessage(JSON.stringify(message));
};
const node = (tag, content, className) => {
  const element = document.createElement(tag);
  if (content !== undefined) element.textContent = content;
  if (className) element.className = className;
  return element;
};
const button = (label, action, className) => {
  const result = node("button", label, className);
  result.type = "button";
  result.addEventListener("click", action);
  return result;
};
const text = (id, value) => {const target = byId(id); if (target.textContent !== value) target.textContent = value;};
const selected = (control, value) => control.setAttribute("aria-pressed", String(value));
const show = page => send("page",{value:pages[page]});
function openDialog(feed) {
  const dialog=byId("add-dialog");
  if(dialog.open)return;
  byId("add-options").open=false;
  const form=byId("feed-form");
  editingFeed=feed?.id||null;
  form.reset();
  form.elements.url.value=feed?.url||"";
  form.elements.name.value=feed?.name||"";
  text("add-title",editingFeed?"Edit subscription":"Add subscription");
  text("submit-feed",editingFeed?"Save changes":"Add subscription");
  feedStatus("");
  dialog.showModal();
  form.elements.url.focus();
}
function feedStatus(message,error=false) {
  const status=byId("feed-status");
  text("feed-status",message);
  status.hidden=!message;
  status.dataset.error=String(error);
}
function setFeedPending(pending) {
  feedPending=pending;
  for(const id of ["submit-feed","cancel-feed","close-add"])byId(id).disabled=pending;
  for(const input of byId("feed-form").querySelectorAll("input"))input.readOnly=pending;
  text("submit-feed",pending?"Working…":editingFeed?"Save changes":"Add subscription");
}
const closeDialog = () => {
  if(feedPending)return;
  byId("add-dialog").close();
  byId("feed-form").reset();
  editingFeed=null;
};
const openImport = () => {
  byId("add-options").open=false;
  byId("import-dialog").showModal();
};
const closeImport = () => {
  byId("import-dialog").close();
  byId("import-form").reset();
};
all("[data-page]").forEach(control => control.addEventListener("click", () => show(control.dataset.page)));
all("[data-action]").forEach(control => control.addEventListener("click", () => send(control.dataset.action)));
all("[data-theme-choice]").forEach(control => control.addEventListener("click", () => send("theme",{value:control.dataset.themeChoice})));
all("[data-finish]").forEach(control => control.addEventListener("click", () => send("matte",{value:String(control.dataset.finish==="matte")})));
all("[data-accent]").forEach(control => control.addEventListener("click", () => send("accent",{value:control.dataset.accent})));
byId("custom-accent").addEventListener("change", event => send("accent",{value:event.target.value}));
byId("open-add").addEventListener("click",()=>openDialog());
byId("add-feed").addEventListener("click",()=>openDialog());
byId("open-import").addEventListener("click",openImport);
byId("close-import").addEventListener("click",closeImport);
byId("import-dialog").addEventListener("close",()=>byId("import-form").reset());
document.addEventListener("click",event=>{
  if(!byId("add-options").contains(event.target))byId("add-options").open=false;
});
byId("close-add").addEventListener("click",closeDialog);
byId("cancel-feed").addEventListener("click",closeDialog);
byId("open-profile-file").addEventListener("click",()=>{closeImport();send("open-profiles");});
byId("close-edit").addEventListener("click",()=>byId("edit-dialog").close());
byId("confirm-dialog").addEventListener("close",event=>{
  if(event.currentTarget.returnValue==="remove" && onConfirm)onConfirm();
  onConfirm=null;
});
function confirmRemoval(title,action){
  const dialog=byId("confirm-dialog");
  text("confirm-title",title);onConfirm=action;dialog.returnValue="cancel";dialog.showModal();
}
byId("remove-profile").addEventListener("click",()=>{
  const id=editId;
  byId("edit-dialog").close();
  confirmRemoval("Remove this profile?",()=>send("remove-profile",{id}));
});
byId("edit-form").addEventListener("submit",event=>{
  event.preventDefault();
  send("rename",{id:editId,value:event.currentTarget.elements.alias.value});
  byId("edit-dialog").close();
});
byId("add-dialog").addEventListener("cancel",event=>{event.preventDefault();closeDialog();});
byId("feed-form").addEventListener("submit",event => {
  event.preventDefault();
  const form = event.currentTarget;
  if(feedPending)return;
  const value=form.elements.url.value.trim();
  try {
    if(new URL(value).protocol!=="https:")throw new Error();
  } catch {
    feedStatus("Enter a valid HTTPS subscription link.",true);
    return;
  }
  setFeedPending(true);
  feedStatus(editingFeed?"Saving subscription…":"Loading configs from your subscription…");
  send("save-feed",{id:editingFeed||"",name:form.elements.name.value,value});
});
byId("import-form").addEventListener("submit",event => {
  event.preventDefault();send("import",{value:event.currentTarget.elements.profile.value});closeImport();
});
byId("network").addEventListener("submit",event => {
  event.preventDefault();
  const form = event.currentTarget;
  send("network",{
    port:form.elements.port.value,probe:form.elements.probe.value,refresh:form.elements.refresh.value,
    reconnect:String(form.elements.reconnect.checked),tray:String(form.elements.tray.checked)
  });
});
byId("bypass-enabled").addEventListener("change",event=>send("bypass-toggle",{value:String(event.currentTarget.checked)}));
byId("tunnel-enabled").addEventListener("change",event=>send("tunnel-mode",{value:String(event.currentTarget.checked)}));
byId("kill-switch").addEventListener("change",event=>send("kill-switch",{value:String(event.currentTarget.checked)}));
const refreshApps=()=>{
  if(appListLoading)return;
  appListLoading=true;appListError="";
  renderBypassApps();send("bypass-app-list");
};
byId("bypass-refresh").addEventListener("click",refreshApps);
byId("bypass-settings").addEventListener("toggle",()=>{
  if(byId("bypass-settings").open && !appListLoaded)refreshApps();
});
byId("bypass-search").addEventListener("input",()=>renderBypassApps());
const selectBypassSection=services=>{
  if(services===bypassServices)return;
  bypassServices=services;
  const search=byId("bypass-search"),label=services?"Find a service":"Find an app";
  search.value="";search.placeholder=label+"…";search.setAttribute("aria-label",label);
  byId("bypass-apps").setAttribute("aria-label",services?"Available services":"Available applications");
  byId("bypass-apps").scrollTop=0;
  selected(byId("bypass-app-tab"),!services);selected(byId("bypass-service-tab"),services);
  renderBypassApps();
};
byId("bypass-app-tab").addEventListener("click",()=>selectBypassSection(false));
byId("bypass-service-tab").addEventListener("click",()=>selectBypassSection(true));
byId("bypass-form").addEventListener("submit",event=>{
  event.preventDefault();send("bypass-domain",{value:event.currentTarget.elements.domain.value});
});
byId("filter").addEventListener("input",() => {count=90;renderServers(true);});
document.addEventListener("keydown",event => {
  if(event.ctrlKey && event.key==="Enter"){event.preventDefault();send("toggle");}
  if(event.key==="Escape")byId("add-options").open=false;
  if(event.ctrlKey && event.key.toLowerCase()==="i"){event.preventDefault();if(!document.querySelector("dialog[open]"))openImport();}
});
function renderTabs(){
  const key = JSON.stringify([state.scope,state.groups.map(feed=>[feed.id,feed.name])]);
  if(key===groupsKey)return;
  groupsKey=key;
  const tabs=byId("feed-tabs");
  tabs.replaceChildren();
  const groups=[{id:null,name:"All"},{id:"",name:"Manual"},...state.groups];
  for(const item of groups){
    const tab=button(item.name,()=>{
      byId("filter").value="";count=90;send("scope",{id:item.id===null?"all":item.id});
    });
    tab.title=item.name;
    selected(tab,item.id===state.scope);tabs.append(tab);
  }
  const current=tabs.querySelector('[aria-pressed="true"]');
  if(current && current.getBoundingClientRect().right>tabs.getBoundingClientRect().right)
    tabs.scrollLeft=current.getBoundingClientRect().left-tabs.getBoundingClientRect().left;
}
function renderServers(force=false){
  if(!state)return;
  const key=JSON.stringify([state.items,state.busy,state.measuring,state.scope]);
  if(!force && key===itemsKey)return;
  itemsKey=key;
  const filter=byId("filter").value.trim().toLowerCase();
  const items=state.items.filter(item => !filter || (item.name+" "+item.source+" "+item.type).toLowerCase().includes(filter));
  const list=byId("server-list");
  const focused=document.activeElement;
  const focusId=focused && focused.dataset.routeId;
  const focusAction=focused && focused.dataset.routeAction;
  list.replaceChildren();
  if(!items.length)list.append(node("div",filter?"No matching configs.":"No configs in this group yet.","empty glass"));
  for(const item of items.slice(0,count)){
    const row=node("article",undefined,"server"+(item.selected?" selected":""));
    const pick=button(undefined,()=>send("use",{id:item.id}),"pick");
    pick.dataset.routeId=item.id;pick.dataset.routeAction="use";
    pick.title=item.name;
    pick.append(node("strong",item.name),node("small",item.type.toUpperCase()+" · "+item.source));
    selected(pick,item.selected);pick.disabled=state.busy;
    const label=item.latency===null?"Untested":item.latency===-2?"Timeout":item.latency<0?"Failed":item.latency+" ms";
    const latency=node("span",label,"latency"+(item.latency<0?" fail":""));
    const test=button("Test",()=>send("test-one",{id:item.id}),"mini");
    test.dataset.routeId=item.id;test.dataset.routeAction="test";test.disabled=state.busy;
    test.setAttribute("aria-label","Test "+item.name);
    const star=button(item.favorite?"★":"☆",()=>send("favorite",{id:item.id}),"mini");
    star.dataset.routeId=item.id;star.dataset.routeAction="star";star.setAttribute("aria-label","Favorite "+item.name);
    const edit=button("⋯",()=>{
      editId=item.id;text("edit-title",item.name);byId("edit-form").reset();byId("edit-dialog").showModal();
    },"mini");
    edit.setAttribute("aria-label","Edit "+item.name);edit.disabled=state.busy || state.feedBusy;
    const actions=node("div",undefined,"row");actions.append(test,star,edit);
    row.append(pick,latency,actions);list.append(row);
    if(focusId===item.id){const target={use:pick,test,star}[focusAction];if(target && !target.disabled)target.focus({preventScroll:true});}
  }
  if(items.length>count)list.append(button("Show more",()=>{count+=90;renderServers(true);},"load-more"));
}
function renderFeeds(){
  const key=JSON.stringify([state.groups,state.feedBusy,state.busy]);
  if(key===feedKey)return;
  feedKey=key;
  const output=byId("feed-list");
  output.replaceChildren();
  if(!state.groups.length){
    const empty=node("div",undefined,"empty glass");
    empty.append(node("p","No subscriptions yet."),button("Add your first subscription",()=>openDialog(),"primary"));
    output.append(empty);
  }
  for(const feed of state.groups){
    const card=node("article",undefined,"glass panel feed"), actions=node("div",undefined,"row");
    const heading=node("div",undefined,"feed-heading");
    const title=node("h2",feed.name);title.dir="auto";
    heading.append(title,node("span",feed.count+(feed.count===1?" config":" configs"),"feed-count"));
    const stamp=feed.updated ? new Date(feed.updated) : null;
    const last=stamp && !isNaN(stamp.valueOf())?"Updated "+stamp.toLocaleString([], {dateStyle:"medium",timeStyle:"short"}):"Ready";
    const info=node("p",feed.refreshing?"Refreshing…":feed.error?"Refresh failed · existing configs kept":last,"hint");
    info.dataset.error=String(feed.error && !feed.refreshing);
    const view=button("View configs",()=>send("scope",{id:feed.id}),"primary");
    const update=button("Refresh",()=>send("update-feed",{id:feed.id}));
    const edit=button("Edit",()=>send("edit-feed",{id:feed.id}));
    const remove=button("Remove",()=>confirmRemoval("Remove this subscription and its configs?",()=>send("delete-feed",{id:feed.id})),"feed-remove");
    for(const action of [update,edit,remove])action.disabled=state.feedBusy||state.busy;
    actions.append(view,update,edit,remove);
    card.append(heading,info,actions);
    output.append(card);
  }
}
function renderBypassApps(){
  const saved=new Map((state?.bypassApps||[]).map(path=>[path.toLowerCase(),path]));
  const apps=new Map(bypassCatalog.map(app=>[app.path.toLowerCase(),app]));
  for(const [key,path] of saved)if(!apps.has(key))apps.set(key,{path,name:path.split("\\").pop(),missing:true});
  const query=byId("bypass-search").value.trim().toLowerCase();
  const matches=[...apps].filter(([,app])=>Boolean(app.service)===bypassServices && (app.name.toLowerCase().includes(query)||app.path.toLowerCase().includes(query)));
  matches.sort(([a,first],[b,second])=>Number(saved.has(b))-Number(saved.has(a))||Number(Boolean(second.running))-Number(Boolean(first.running))||first.name.localeCompare(second.name));
  const list=byId("bypass-apps"), focus=document.activeElement?.dataset.app;
  const scroll=list.scrollTop;
  list.replaceChildren();
  for(const [key,app] of matches){
    const enabled=saved.has(key), row=node("li"), info=node("span"), title=node("strong",app.name);
    info.title=app.path;
    info.append(title,node("small",app.missing?"Saved · app not detected":app.running?"Running":app.path.split("\\").pop()));
    const toggle=button(enabled?"Disable":"Enable",()=>send("bypass-app",{id:enabled?"disable":"enable",value:app.path}),enabled?"feed-remove":undefined);
    toggle.setAttribute("aria-label",(enabled?"Disable bypass for ":"Enable bypass for ")+app.name);
    toggle.dataset.app=key;toggle.disabled=Boolean(state?.busy);
    const icon=app.icon?node("img"):node("span",app.name.charAt(0).toUpperCase(),"program-icon");
    if(app.icon){icon.src=app.icon;icon.alt="";icon.loading="lazy";}
    else icon.setAttribute("aria-hidden","true");
    row.append(icon,info,toggle);list.append(row);
    if(focus===key && !toggle.disabled)toggle.focus({preventScroll:true});
  }
  list.scrollTop=scroll;
  byId("bypass-refresh").disabled=appListLoading;
  const status=byId("bypass-app-status");
  const message=appListLoading?"Finding programs…":appListError||(!matches.length&&appListLoaded?(bypassServices?"No services found.":"No apps found."):"");
  text("bypass-app-status",message);status.hidden=!message;
}
function renderBypass(){
  byId("bypass-enabled").checked=Boolean(state.bypass);
  byId("tunnel-enabled").checked=Boolean(state.tunnel);
  byId("tunnel-enabled").disabled=state.busy;
  const key=JSON.stringify([state.bypassApps,state.bypassDomains,state.busy]);
  if(key===bypassKey)return;
  bypassKey=key;
  byId("bypass-enabled").disabled=state.busy;
  byId("bypass-form").querySelector("button").disabled=state.busy;
  renderBypassApps();
  const list=byId("bypass-domains");
  list.replaceChildren();
  for(const entry of state.bypassDomains||[]){
    const row=node("li"), name=node("span",entry);
    const remove=button("Remove",()=>send("bypass-remove",{value:entry}),"feed-remove");
    remove.setAttribute("aria-label","Remove "+entry);remove.disabled=state.busy;
    row.append(name,remove);list.append(row);
  }
}
function render(snapshot){
  state=snapshot;
  const root=document.documentElement;
  root.dataset.theme=state.dark?"dark":"light";root.dataset.finish=state.matte?"matte":"glass";root.dataset.connected=String(state.connected);
  root.style.setProperty("--accent",state.accent);root.style.setProperty("--ink",state.ink);root.style.setProperty("--link",state.accessibleAccent);
  const current=Object.keys(pages).find(name=>pages[name]===state.page)||"home";
  if(current==="configs" && (previousView!==current || previousScope!==state.scope)){
    byId("filter").value="";count=90;itemsKey=null;
  }
  previousScope=state.scope;
  if(current!==previousView){
    Object.keys(pages).forEach(name=>byId(name).hidden=name!==current);
    all("nav [data-page]").forEach(control=>control.setAttribute("aria-current",control.dataset.page===current || current==="feeds"&&control.dataset.page==="configs"?"page":"false"));
    byId("viewport").scrollTop=0;
    previousView=current;
  }
  text("header-state",state.status);text("connection-state",state.status);text("route-name",state.active||"Choose a config");text("route-latency",state.latency||"");
  text("routing-mode",(state.tunnel?"WINDOWS TUNNEL":"WINDOWS SYSTEM PROXY")+(state.killSwitchActive?" · KILL SWITCH":""));
  text("connect-text",state.busy?"Cancel":state.connected?"Disconnect":"Connect");
  text("traffic",state.down?"↓ "+state.down+"     ↑ "+state.up+(state.uptime?"     ·     "+state.uptime:""):(state.uptime?"Connected for "+state.uptime:"No active traffic"));
  text("notice",state.message||"");
  if(current==="configs"){
    text("test",state.measuring?"Cancel test":"Test servers");byId("test").disabled=state.feedBusy || (state.busy && !state.measuring);
    selected(document.querySelector("[data-action=latency-sort]"),state.sort===1);
    renderTabs();renderServers();
  }
  if(current==="feeds")renderFeeds();
  if(current==="logs")text("events",state.events.join("\n")||"No events recorded.");
  if(current==="settings"){
    renderBypass();
    const ks=byId("kill-switch");ks.checked=Boolean(state.killSwitch);ks.disabled=state.busy;
    all("[data-theme-choice]").forEach(control=>selected(control,control.dataset.themeChoice===state.theme));
    all("[data-finish]").forEach(control=>selected(control,control.dataset.finish===(state.matte?"matte":"glass")));
    all("[data-accent]").forEach(control=>selected(control,control.dataset.accent===state.accent.toLowerCase()));
    if(/^#[a-f0-9]{6}$/i.test(state.accent))byId("custom-accent").value=state.accent;
    text("engine","sing-box "+state.version+" · "+(state.bundled?"Included with Lumen VPN":state.ready?"Installed":"Not installed"));
    text("app-version","Lumen VPN · Version "+state.appVersion);
    const engineActions=byId("engine-actions");
    if(engineActions)engineActions.hidden=Boolean(state.bundled);
    const key=JSON.stringify([state.port,state.probe,state.refresh,state.reconnect,state.tray]);
    if(networkKey!==key){
      networkKey=key;
      const form=byId("network");
      form.elements.port.value=state.port;form.elements.probe.value=state.probe;form.elements.refresh.value=state.refresh;
      form.elements.reconnect.checked=state.reconnect;form.elements.tray.checked=state.tray;
    }
  }
}
if(api){api.addEventListener("message",event=>{
  const data=event.data;
  if(data.kind==="feed-edit")openDialog(data);
  else if(data.kind==="feed-result"){
    setFeedPending(false);
    if(data.ok)closeDialog();
    else feedStatus(data.message||"Could not save subscription.",true);
  } else if(data.kind==="bypass-result"){
    const status=byId("bypass-status");
    text("bypass-status",data.message);status.dataset.error=String(data.error);status.hidden=false;
    if(data.clearDomain)byId("bypass-form").reset();
  } else if(data.kind==="kill-switch-result"){
    const status=byId("kill-switch-status");
    text("kill-switch-status",data.message);status.dataset.error=String(data.error);status.hidden=false;
  } else if(data.kind==="bypass-app-list"){
    appListLoading=false;
    appListError=data.error||"";
    if(data.apps){bypassCatalog=data.apps;appListLoaded=true;}
    renderBypassApps();
  } else render(data);
});send("ready");}
else window.addEventListener("message",event=>{
  if(mobilePort || event.data!=="small-vpn" || !event.ports.length)return;
  mobilePort=event.ports[0];
  mobilePort.onmessage=message=>render(JSON.parse(message.data));
  send("ready");
});
