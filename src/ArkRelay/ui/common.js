'use strict';

const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const esc = v => String(v).replace(/[&<>"']/g, c => ({'&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;'}[c]));
const num = v => v.toLocaleString('zh-CN');
const pct = n => n > 0.9995 && n < 1 ? '>99.9%' : n > 0 && n < 0.0005 ? '<0.1%' : `${+(n * 100).toFixed(1)}%`;
const time = s => new Date(s).toLocaleString('zh-CN', {month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hour12: false});
const icons = {
  dashboard:'M3 3h7v8H3z M14 3h7v5h-7z M14 12h7v9h-7z M3 15h7v6H3z',
  plan:'M4 18l4-6 5 3 6-10 M15 5h4v4 M3 21h18',
  box:'M3 7l9-5 9 5-9 5z M3 7v10l9 5 9-5V7 M12 12v10 M7 5l9 5',
  person:'M16 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0z M4 21v-2a6 6 0 0 1 6-6h4a6 6 0 0 1 6 6v2',
  team:'M14 8a4 4 0 1 1-8 0 4 4 0 0 1 8 0z M2 20v-1a5 5 0 0 1 5-5h6a5 5 0 0 1 5 5v1 M17 4a4 4 0 0 1 0 8 M19 15q3 1 3 5',
  star:'M12 2l2.6 7.4L22 12l-7.4 2.6L12 22l-2.6-7.4L2 12l7.4-2.6z M4 3v4 M2 5h4',
  log:'M5 4h15v16H5z M3 8h4 M3 12h4 M3 16h4 M10 8h6 M10 12h6 M10 16h4',
  settings:'M12 3a9 9 0 1 0 0 18 9 9 0 1 0 0-18z M12 9a3 3 0 1 0 0 6 3 3 0 1 0 0-6z M12 1v4 M12 19v4 M1 12h4 M19 12h4 M4 4l3 3 M17 17l3 3 M4 20l3-3 M17 7l3-3',
  right:'M9 5l7 7-7 7', back:'M15 5l-7 7 7 7', next:'M4 12h16 M13 5l7 7-7 7',
  refresh:'M20 11a8 8 0 0 0-14-5L3 9 M3 4v5h5 M4 13a8 8 0 0 0 14 5l3-3 M21 20v-5h-5',
  plus:'M4 12h16 M12 4v16', close:'M5 5l14 14 M5 19L19 5', check:'M4 12l5 5L20 6',
  play:'M7 4l13 8-13 8z', stop:'M6 6h12v12H6z', edit:'M4 15L16 3l5 5L9 20l-6 1z M13 6l5 5',
  monitor:'M2 4h20v13H2z M12 17v4 M7 21h10', phone:'M6 2h12v20H6z M11 18h2',
  base:'M3 21V10l9-7 9 7v11z M9 21v-7h6v7 M12 7v3 M10.5 8.5h3',
  friends:'M7 5H3v9l7 6 5-5 M17 5h4v8l-5 5-7-7 M7 5l5 2 5-2 M12 7l-5 5',
  fight:'M3 3l4 1 12 13-2 2L4 7z M14 20l6-6 M18 18l3 3 M15 8l3-4 3-1-1 4-3 3 M10 15l-5 6 M4 14l6 6',
  award:'M3 8h18v4H3z M5 12v9h14v-9 M12 8v13 M12 8C4 8 4 2 7 2c3 0 5 6 5 6s2-6 5-6c3 0 3 6-5 6z',
  scan:'M9 3H3v6 M15 3h6v6 M3 15v6h6 M21 15v6h-6 M5 12h14',
  image:'M3 4h18v16H3z M3 16l6-6 7 7 2-2 3 3 M16 7v2h2V7z',
  target:'M20 12a8 8 0 1 1-8-8 M16 12a4 4 0 1 1-4-4 M12 12l8-8 M17 7V4l3-2v3h3l-3 2z',
  bolt:'M14 2L4 14h7l-1 8 10-12h-7z', clock:'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0z M12 7v5l4 2',
  calendar:'M4 5h16v16H4z M8 3v4 M16 3v4 M4 10h16 M8 14h2 M14 14h2',
  down:'M12 3v13 M7 11l5 5 5-5 M4 16v5h16v-5', up:'M12 16V3 M7 8l5-5 5 5 M4 16v5h16v-5',
  folder:'M3 6V4h7l2 3h9v13H3z M3 10h18', external:'M12 5H4v15h15v-8 M14 3h7v7 M21 3L10 14',
  search:'M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0z M15 15l6 6',
  tune:'M3 7h8 M15 7h6 M3 17h4 M11 17h10 M11 4h4v6h-4z M7 14h4v6H7z',
  alert:'M12 3L2 21h20z M12 9v5 M12 17v.4', info:'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0z M12 11v5 M12 8v.2',
  bin:'M4 6h16 M9 6V3h6v3 M6 6l1 15h10l1-15 M10 10v7 M14 10v7'
};
function icon(key, size=18) {
  return `<svg class="icon" width="${size}" height="${size}" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" fill="${['play','stop'].includes(key)?'currentColor':'none'}" aria-hidden="true"><path d="${icons[key]}"/></svg>`;
}
function btn(text, action, symbol='', cls='', data='') {
  return `<button type="button" class="btn ${cls}" data-act="${action}" data-val="${esc(data)}">${symbol ? icon(symbol,16):''}${esc(text)}</button>`;
}
function goto(text, key, sym='') { return btn(text,'page',sym,'link',key); }
function heading(title, action='', hint='') {
  return `<div class="card-title"><div><h2>${esc(title)}</h2>${hint?`<p>${esc(hint)}</p>`:''}</div>${action}</div>`;
}
function field(label, name, value, max, min=0, step=1) {
  return `<label class="field"><span>${esc(label)}</span><input type="number" name="${name}" value="${value}" min="${min}" max="${max}" step="${step}" required></label>`;
}
function options(entries, selected) {
  return entries.map(([id,text])=>`<option value="${esc(id)}" ${String(id)===String(selected)?'selected':''}>${esc(text)}</option>`).join('');
}
function select(label,name,entries,selected) {
  return `<label class="field"><span>${esc(label)}</span><select name="${name}">${options(entries,selected)}</select></label>`;
}
function check(label,name,value,disabled=false) {
  return `<label class="checkbox"><input type="checkbox" name="${name}" ${value?'checked':''} ${disabled?'disabled':''}>${esc(label)}</label>`;
}
function switcher(key, enabled, label) {
  return `<button class="switch${enabled?' on':''}" role="switch" aria-label="${esc(label)}" aria-checked="${enabled}" data-act="toggle" data-val="${key}"><i></i></button>`;
}
function tag(text, type='') { return `<span class="tag ${type}">${esc(text)}</span>`; }
function empty(sym,title,body,action='') {
  return `<div class="empty"><div class="empty-icon">${icon(sym,27)}</div><strong>${esc(title)}</strong><p>${esc(body)}</p>${action}</div>`;
}
let view, catalog, stages, snapshot, version, page='today', frame=null, pendingScan=null, busy=false;
let lastId=0, timer, pendingLeave=null;
const pending = new Map();
function call(op,data=null) {
  return new Promise((resolve,reject)=>{
    const id=++lastId;
    pending.set(id,{resolve,reject});
    window.chrome.webview.postMessage({id,op,data});
  });
}
window.chrome.webview.addEventListener('message', ({data})=>{
  if (data.notice) { onNotice(data.notice); return; }
  const task=pending.get(data.id);
  if (!task) throw Error('没有对应的界面请求。');
  pending.delete(data.id);
  if (data.error) task.reject(Error(data.error));
  else task.resolve(data.result);
});
function toast(text, error=false) {
  clearTimeout(timer);
  const el=$('#toast'); el.textContent=text; el.className=error?'show bad':'show';
  timer=setTimeout(()=>{el.className='';},error?7500:2800);
}
function problem(error) {
  const el=$('#modal[open] .form-error');
  if (el) { el.textContent=error.message; el.hidden=false; }
  else toast(error.message,true);
}
window.addEventListener('unhandledrejection', e=>problem(e.reason));
window.addEventListener('error', e=>problem(Error(e.message)));
function modal(title,body,actions='',width='normal') {
  const el=$('#modal');
  el.className=width;
  el.innerHTML=`<form id="dialogForm"><div class="modal-title"><h2>${esc(title)}</h2><button type="button" aria-label="关闭" class="close" data-act="close">${icon('close')}</button></div><div class="modal-body">${body}</div><div class="form-error" role="alert" hidden></div><div class="modal-footer">${actions}</div></form>`;
  if (!el.open) el.showModal();
  $('#dialogForm').addEventListener('submit',async event=>{
    event.preventDefault();
    const submit=event.submitter;
    if (!submit) return;
    submit.disabled=true;
    try { await actionsMap[submit.dataset.submit](submit.dataset.val,submit); }
    catch (error) { problem(error); }
    finally { submit.disabled=false; }
  });
}
function submit(text,action,value='') {
  return `<button class="btn primary" type="submit" data-submit="${action}" data-val="${esc(value)}">${esc(text)}</button>`;
}
const cancel = () => btn('取消','close','','quiet');
function closeDialog() {
  if (busy) { toast('请先停止当前操作。',true); return; }
  $('#modal').close();
  pendingLeave=null;
}
$('#modal').addEventListener('cancel',e=>{e.preventDefault(); if (busy) call('stop'); else closeDialog();});
function amount(form,name) {return form.elements.namedItem(name).valueAsNumber;}
async function save(profile, message='已保存') {
  view=await call('save',profile);
  if ($('#modal').open) closeDialog();
  render();
  if(message) toast(message);
}
function itemName(id) {return id==='EXP'?'作战记录经验':catalog.items[id];}
const baseProgress=()=>({elite:0,level:1,xp:0,skill:1,mastery:[0,0,0],modules:{}});
const levelText=p=>`${['精零','精一','精二'][p.elite]} ${p.level} 级`;
const operatorIds=()=>Object.keys(catalog.operators).sort((a,b)=> {
  const ops=catalog.operators, roster=view.profile.roster;
  return Number(b in roster)-Number(a in roster)||ops[b].rarity-ops[a].rarity||ops[a].name.localeCompare(ops[b].name,'zh-CN');
});
const actionsMap = {
  close:closeDialog,
  leave:async choice=>{
    const {resume,persist}=pendingLeave;
    closeDialog();
    if(choice==='save'){
      const saving=actionsMap[persist]();
      if(!saving)return; // Field validation kept the editor open.
      await saving;
    }else render();
    await resume();
  },
  open:key=>call('open',key),
  page:key=>{page=key; $('#main').scrollTop=0;render();},
  stop:async()=>{await call('stop'); if($('#statusText'))$('#statusText').textContent='正在停止…';}
};
document.addEventListener('click', async event=>{
  const button=event.target.closest('button[data-act]');
  if (!button || button.disabled) return;
  const action=actionsMap[button.dataset.act];
  if(!action) throw Error(`没有可执行的动作 ${button.dataset.act}`);
  button.disabled=true;
  try {
    const run=()=>action(button.dataset.val,button);
    if(!button.closest('#modal')&&confirmEdits(button.dataset.act,run))return;
    await run();
  }
  catch(error) {problem(error);}
  finally {button.disabled=false;}
});
