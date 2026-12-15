'use strict';

function settingsPage() {
  const d=view.device;
  return `<div class="split setup"><form class="card" id="deviceForm">${heading('连接方式',tag('国服'),'请将游戏停在主界面，关闭弹窗，保持 16∶9 横屏，至少 1280 × 720。')}
    <div class="segments">${[['adb','模拟器 / 安卓手机'],['pc','Windows 客户端']].map(([k,v])=>`<label><input type="radio" name="platform" value="${k}" ${d.platform===k?'checked':''}><span>${v}</span></label>`).join('')}</div>
    <div id="android">${select('游戏渠道','client',[['Official','官方服'],['Bilibili','B 服']],d.client)}
      <div class="section-label">ADB 程序 ${btn('下载平台工具','open','external','link mini','adb')}</div>
      <div class="inline path"><span id="adbName" class="grow" title="${esc(d.adb)}">${esc(d.adb||'尚未选择 adb.exe')}</span>${btn('选择文件','chooseAdb','folder','mini')}</div>
      <div class="section-label">设备序列号或模拟器地址 ${btn('刷新设备','devices','refresh','link mini')}</div>
      <input type="text" aria-label="序列号或地址" name="address" maxlength="128" placeholder="127.0.0.1:16384" list="ports" value="${esc(d.address)}">
      <datalist id="ports">${options(['127.0.0.1:16384','127.0.0.1:5555','127.0.0.1:62001'].map(x=>[x,x]),'')}</datalist>
      <div id="devices"></div><p class="hint">模拟器请打开 ADB 调试并核对端口。安卓手机请通过 USB 连接，授权后刷新设备。</p>
    </div>
    <div id="win"><div class="callout">${icon('monitor')}请打开一个标题为“明日方舟”的游戏窗口，不要最小化。执行时识别引擎可能会临时移动游戏窗口。</div>
      <p class="hint">采用窗口截图和后台消息控制。如画面全黑，请先确认游戏与舟策权限一致，并尝试窗口模式。</p></div>
    <div class="inline">${btn('保存连接','saveDevice','check','primary')}${btn('保存并识别','run','scan','','preview')}</div>
  </form><div class="stack">
    <div class="card">${heading('识别引擎',view.installed?tag('已安装','good'):tag('未安装','warm'),`MaaAssistantArknights ${version} · Windows x64`)}
      ${view.installed?`<p>可以读取游戏画面或从截图测试识别。扫描档案与托管需要实际操作游戏。</p><div class="inline">${btn('测试截图','image','image')}${btn('扫描档案','run','scan','','scan')}</div>`:`<p>从官方 GitHub 下载约 282 MB，或导入同版本原始 ZIP。安装前会校验 SHA-256。</p>
      <div class="inline">${btn('下载安装','install','down','primary','download')}${btn('导入 ZIP','install','folder','','file')}</div>`}
      <div class="lower">${btn('MAA 官方发布页','open','external','link','maa')}${btn('使用条款','open','','link','terms')}</div></div>
    <div class="card">${heading('档案管理',tag('仅存本机'))}<p>导出包含养成、库存和托管设置，不含连接信息、截图与执行记录。</p><div class="inline">${btn('导出档案','export','down')}${btn('导入档案','import','up','','profile')}</div></div>
    </div></div>
    <div class="card fine"><b>数据位置</b><p class="path-value">${esc(view.home)}</p><p>舟策是独立社区工具，使用开源 MaaCore 执行识别与操作。请在开始前确认渠道与账号一致。执行日志可能包含游戏画面，分享前请检查隐私信息。</p></div>`;
}
function bindSettings() {
  const form=$('#deviceForm'),f=form.elements;
  function update() {$('#win').hidden=f.platform.value!=='pc';$('#android').hidden=f.platform.value!=='adb';}
  form.addEventListener('change',update);
  form.onsubmit=e=>{e.preventDefault();actionsMap.saveDevice();};
  update();
}
function readDevice() {
  const f=$('#deviceForm').elements;
  return {...view.device,client:f.client.value,address:f.address.value.trim(),platform:f.platform.value};
}
async function configure() {
  view=await call('device',readDevice());frame=null;
}
function frameHtml(frame) {
  const o=frame.observation;
  return `<div class="capture"><img src="data:image/jpeg;base64,${frame.jpeg}" alt="游戏画面">
    <svg viewBox="0 0 1280 720" preserveAspectRatio="none" aria-hidden="true">${o.evidence.map(m=>`<rect x="${m.x}" y="${m.y}" width="${m.width}" height="${m.height}" rx="3" stroke="#6effce" stroke-width="3" fill="#00ffc4" fill-opacity=".12"/>`).join('')}</svg></div>
    <div class="line">${tag(o.scene,o.ready?'good':'warm')}<span class="grow">${o.width} × ${o.height}</span><span>${esc(frameSource)}</span></div>
    <div class="evidence">${o.evidence.map(m=>tag(`${m.name} ${m.score.toFixed(2)}`)).join('')}</div>`;
}
function showFrame() {
  modal('画面识别',frameHtml(frame)+`<p class="hint">${esc(frame.observation.hint)} 仅用于查看，本图不会触发操作。</p>`,btn('关闭','close','','primary'),'wide');
}
function progress(title,running) {
  busy=true;
  modal(title,`<div class="progress" role="status"><i class="spinner"></i><b id="statusText">正在准备…</b></div>
    <div id="progressFrame"></div><div id="progressLog"></div>`,btn('停止','stop','stop','danger'),running?'wide':'normal');
  $('#modal .close').disabled=true;
}
function onNotice(n) {
  if(n.kind==='scan') pendingScan=n.scan;
  if(n.kind==='frame') {
    frame=n.frame;
    frameSource='实时截取 '+new Date().toLocaleTimeString('zh-CN',{hour:'2-digit',minute:'2-digit',hour12:false});
    if($('#progressFrame'))$('#progressFrame').innerHTML=frameHtml(frame);
    return;
  }
  const text=$('#statusText');
  if(text)text.textContent=n.text;
  if(n.kind==='status'||!$('#progressLog'))return;
  const entry=document.createElement('p');
  const label={step:'开始',settled:'结算',finished:'完成',error:'中断',stopped:'停止',done:'结束',scan:'扫描'}[n.kind];
  entry.textContent=`${label}　${n.text}${n.runs?`　${n.runs} 局 · ${n.spent} 理智`:''}`;
  $('#progressLog').prepend(entry);
}
const runNames={preview:'识别画面',daily:'开始托管',scan:'扫描干员和仓库',roster:'扫描干员',depot:'扫描仓库'};
async function start(mode) {
  if(page==='settings')await configure();
  else view=await call('refresh');
  render();
  if(!view.installed){actionsMap.page('settings');toast('请先安装识别引擎。');return;}
  if(view.device.platform==='adb'&&!view.device.adb){actionsMap.page('settings');toast('请先选择 adb.exe。');return;}
  if(mode==='preview'){await perform(mode);return;}
  const d=view.profile.daily,plan=view.plan;
  let list='';
  if(mode==='daily'){
    const enabled=queue().filter(x=>x[3]);
    if(!enabled.length)throw Error('请至少启用一个日常任务。');
    const blocked=d.mode!=='off'&&!plan.next&&(d.mode==='fixed'||!view.profile.stockConfirmed||!d.allowed.length);
    if(blocked) {
      modal('作战暂不可用',`<p>${esc(plan.reason)}</p><p class="hint">可以调整设置，或关闭作战只执行其他日常。</p>`,cancel()+btn('调整作战','fight','tune','primary')+(d.mode==='goal'&&!view.profile.stockConfirmed?btn('核对仓库','goStock','box'):''));
      return;
    }
    list=enabled.map(([key,title,info])=>`<div class="line">${icon(key)}<div class="grow"><b>${esc(title)}</b><p>${esc(info)}</p></div></div>`).join('')+
      `<div class="callout">${icon('info')}<span>${plan.next?`第一局 ${esc(plan.next)}　`:''}${esc(plan.reason)} 不使用理智药或源石。</span></div>`;
  }else list=`<p>引擎会在游戏内打开${{roster:'干员列表',depot:'仓库',scan:'干员列表和仓库'}[mode]}并翻页。识别完成后，你可以先查看结果，再决定是否合并到当前档案。</p>`;
  modal(runNames[mode],`<div class="operator-top">${icon('monitor',22)}<b>${deviceLabel()}</b>${view.device.platform==='adb'?tag(view.device.address):''}</div>${list}
    <p class="hint">请确认当前账号与档案一致，游戏停在主界面。执行期间请勿操作游戏。可按 Esc 停止发送操作。</p>`,cancel()+btn('确认执行','perform','play','primary',mode));
}
async function perform(mode) {
  frame=null;pendingScan=null;
  progress(runNames[mode],true);
  try {
    view=await call('run',mode);
  }catch(error){
    busy=false;closeDialog();view=await call('refresh');render();
    modal('执行已停止',`${frame?frameHtml(frame):''}<p class="error-text">${esc(error.message)}</p><p class="hint">已确认的结算保留在本地。游戏中的当前作战可能仍会继续，请核对后再操作。</p>`,btn('连接设置','goSettings','settings')+btn('知道了','close','','primary'),frame?'wide':'normal');
    return;
  }finally {busy=false;}
  closeDialog();render();
  if(pendingScan)await review(pendingScan);
  else if(mode==='preview')showFrame();
  else {
    const final=view.history[0];
    modal('本次调度结束',`<div class="mini-stats"><div><b>${final.runs}</b>局完成</div><div><b>${final.spent}</b>理智已结算</div></div><p>${esc(final.text)}</p>`,btn('查看记录','goHistory','log')+btn('完成','close','','primary'));
  }
}
async function review(scan) {
  scanDraft=await call('merge',scan);
  const stock=scan.stock,box=scan.roster,old=view.profile;
  let body='<p>只合并已识别的信息。未识别的旧库存与干员会保留，低于当前记录的练度不会覆盖原值。合并后请核对库存。</p>';
  if(scan.orundum!==null)body+=`<p>合成玉将更新为 ${num(scan.orundum)}。</p>`;
  if(scan.warnings.length)body+=`<div class="callout warning">${scan.warnings.map(esc).join('<br>')}</div>`;
  if(stock){
    const retained=Object.keys(old.stock).filter(id=>!(id in stock)&&old.stock[id]>0);
    body+=`<div class="section-label">识别到 ${Object.keys(stock).length} 种材料</div>`;
    if(retained.length)body+=`<p class="warn-text">本次未识别，仍保留原值：${retained.map(id=>esc(itemName(id))).join('、')}</p>`;
    body+=`<div class="review-grid">${Object.entries(stock).map(([id,v])=>`<div>${esc(itemName(id))}<b>${num(old.stock[id]||0)} → ${num(v)}</b></div>`).join('')}</div>`;
  }
  if(box)body+=`<div class="section-label">识别到 ${Object.keys(box).length} 名干员</div><div class="review-grid">${Object.entries(box).map(([id,v])=>`<div>${esc(catalog.operators[id].name)}<b>${levelText(v)}${levelText(v)===levelText(scanDraft.roster[id])?'':' · 保留旧值'}</b></div>`).join('')}</div>`;
  modal('核对扫描结果',body,cancel()+btn('合并到当前档案','merge','check','primary',stock?'stock':'roster'),'wide');
}
Object.assign(actionsMap,{
  run:start,perform,showFrame,
  goHistory:()=>{closeDialog();actionsMap.page('history');},
  goSettings:()=>{closeDialog();actionsMap.page('settings');},
  goStock:()=>{closeDialog();actionsMap.page('stock');},
  saveDevice:async()=>{await configure();render();toast('连接设置已保存');},
  chooseAdb:async()=>{
    const adb=await call('chooseAdb');
    view.device.adb=adb;
    $('#adbName').textContent=adb||'尚未选择 adb.exe';$('#adbName').title=adb;
  },
  devices:async()=>{
    const el=$('#devices');el.textContent='正在读取设备…';
    try {
      const devices=await call('devices');
      el.innerHTML=devices.length?devices.map(d=>btn(`${d.model} ${d.serial} · ${d.state}`,'setAddress','','mini',d.serial)).join(''):'暂无设备，请核对 USB 授权或填写本机模拟器端口。';
    }catch(error){el.textContent=error.message;}
  },
  setAddress:v=>{$('#deviceForm').elements.address.value=v;},
  image:async()=>{
    const result=await call('image');
    if(result){frame=result;frameSource='导入截图';showFrame();}
  },
  install:async key=>{
    progress('安装识别引擎',false);
    try {view=await call('install',key);}
    finally {busy=false;closeDialog();}
    render();
    if(view.installed)toast('识别引擎已安装');
  },
  export:async()=>{if(await call('export'))toast('已导出本地档案');},
  import:async key=>{
    const result=await call('import',key);
    if(!result)return;
    if(key==='stock')await review(result);
    else{
      importDraft=result;
      modal('导入舟策档案',`<p>将替换本地的 ${Object.keys(view.profile.roster).length} 名干员、库存、目标、寻访预算与日常设置。上一版档案会保存在 profile.json.bak。</p>
      <div class="callout">${Object.keys(result.roster).length} 名干员 · ${Object.keys(result.stock).length} 种材料 · ${Object.keys(result.goals).length} 个干员目标</div>`,cancel()+btn('确认替换','replace','check','primary'));
    }
  },
  replace:async()=>{await save(importDraft,'已导入，请核对库存和设置');actionsMap.page('stock');},
  merge:async key=>{await save(scanDraft,'已合并。请检查识别结果并确认库存。');actionsMap.page(key);}
});
