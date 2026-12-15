'use strict';

const pages={
  today:['今日调度','dashboard',todayPage],
  goals:['养成计划','plan',goalsPage],
  roster:['干员档案','person',rosterPage],
  stock:['材料仓库','box',stockPage],
  team:['队伍分析','team',advicePage],
  pulls:['寻访建议','star',pullsPage],
  history:['执行记录','log',historyPage],
  settings:['连接设置','settings',settingsPage]
};
const weekdays='一二三四五六日';
const dailyModes={off:'关闭作战',fixed:'指定关卡',goal:'按目标刷取'};
let frameSource='', scanDraft, importDraft;
const deviceLabel=()=>view.device.platform==='pc'?'PC 客户端':view.device.client==='Official'?'安卓 · 官服':'安卓 · B 服';
function navButton(key) {
  return `<button type="button" class="nav${page===key?' active':''}" ${page===key?'aria-current="page"':''} data-act="page" data-val="${key}">${icon(pages[key][1],19)}${pages[key][0]}</button>`;
}
function dirtyStock(){
  return $$('[data-item]').some(el=>el.validity.badInput||el.value!==el.defaultValue);
}
function confirmEdits(action,resume){
  if(!['page','import','install','run'].includes(action))return false;
  let title,persist,caption;
  if(page==='stock'&&dirtyStock()){
    title='库存';persist='saveStock';caption='确认库存';
  }else if(page==='pulls'&&Object.entries(readPulls()).some(([key,n])=>view.profile.pulls[key]!==n)){
    title='寻访预算';persist='savePulls';caption='保存预算';
  }else if(page==='settings'&&action!=='run'&&Object.entries(readDevice()).some(([key,n])=>view.device[key]!==n)){
    title='连接设置';persist='saveDevice';caption='保存连接';
  }else return false;
  pendingLeave={resume,persist};
  modal(title+'有未保存的修改','<p>可以留在当前页继续编辑，或先保存再继续。</p>',
    btn('放弃修改','leave','','danger-text','discard')+btn('继续编辑','close')+btn(caption+'并继续','leave','check','primary','save'));
  return true;
}
function render() {
  const headActions={
    today:btn('识别画面','run','scan','','preview')+btn('开始托管','run','play','primary','daily'),
    goals:btn('作战设置','fight','tune')+btn('添加目标','pick','plus','primary','goal'),
    roster:btn('手动录入','pick','plus','','roster')+btn('扫描干员和仓库','run','scan','primary','scan'),
    stock:btn('查看缺口','page','plan','','goals'),
    team:btn('干员档案','page','person','','roster'),
    pulls:btn('队伍分析','page','team','','team'),
    history:btn('刷新','refresh','refresh'),
    settings:btn('本地数据','open','folder','','data')+btn('GitHub','open','external','','repo')
  };
  $('#nav').innerHTML=`<div class="nav-label">工作台</div>${navButton('today')}${navButton('goals')}${navButton('roster')}${navButton('stock')}<div class="nav-label">决策与记录</div>${navButton('team')}${navButton('pulls')}${navButton('history')}`;
  $('#railBottom').innerHTML=navButton('settings')+`<div class="engine"><i class="dot ${view.installed?'green':''}"></i><span>${view.installed?'MAA '+esc(version):'引擎未安装'}</span></div>`;
  const [,month,day]=view.gameDate.split('-');
  $('#head').innerHTML=`<div class="title"><h1>${pages[page][0]}</h1>${page==='today'?`<span title="按国服 04:00 换日">${month} 月 ${day} 日　星期${weekdays[view.plan.weekday-1]}</span>`:''}</div><div class="inline">${headActions[page]}</div>`;
  $('#page').innerHTML=pages[page][2]();
  $('#footer').innerHTML=`<span>舟策　·　国服数据 ${esc(snapshot)}</span><span>数据来源：${btn('企鹅物流数据统计（penguin-stats.io）','open','','link mini','stats')} · CC BY-NC 4.0</span>`;
  if(page==='stock'||page==='roster')setupSearch($('#page'));
  if(page==='stock'){
    const badge=$('.stock-tools .tag'), text=badge.textContent, style=badge.className;
    $('.stock-grid').addEventListener('input',()=>{
      const dirty=dirtyStock();
      badge.textContent=dirty?'修改未保存':text;
      badge.className=dirty?'tag warm':style;
    });
  }
  if(page==='pulls')bindPulls();
  if(page==='settings')bindSettings();
}
function queue() {
  const d=view.profile.daily;
  const fightInfo={off:'可指定关卡，或根据材料缺口动态选关',fixed:`${d.stage}　·　最多 ${d.maxRuns} 次　·　上限 ${d.budget} 理智`,goal:`已选 ${d.allowed.length} 关　·　最多 ${d.maxRuns} 次　·　上限 ${d.budget} 理智`};
  return [
    ['base','基建收菜','收取产物、订单与信赖，保留现有排班',d.base],
    ['friends','访问好友','依次访问好友基建，获取信用',d.friends],
    ['fight',d.mode==='off'?'代理作战':`代理作战 · ${dailyModes[d.mode]}`,fightInfo[d.mode],d.mode!=='off'],
    ['award',d.signIn&&!d.award?'活动签到':'任务领奖',d.signIn?(d.award?'领取每日、每周奖励和限时签到':'仅领取限时签到奖励'):'领取每日与每周任务奖励',d.award||d.signIn]
  ];
}
function todayPage() {
  const {daily:d,goals,materialGoals,stockConfirmed}=view.profile,{next,reason,missing}=view.plan;
  const entries=queue(),count=entries.filter(x=>x[3]).length;
  const title=d.mode==='off'?(count?'只做日常，保留理智':'尚未选择任务'):next?(d.mode==='goal'?'按需刷取':'指定关卡')+`　${next}`:'代理作战已暂停';
  const desc=d.mode==='off'?'按队列依次执行，完成后自动停止。':reason;
  const targets=Object.keys(goals).length+Object.keys(materialGoals).length;
  let goalsBody;
  if(!targets)goalsBody=`<div class="card">${heading('养成进度',goto('查看计划','goals'))}${empty('target','添加第一个目标','从干员练度或需要的材料开始。',btn('添加目标','pick','plus','soft','goal'))}</div>`;
  else goalsBody=`<div class="card">${heading('养成进度',goto('查看计划','goals'))}
    <div class="mini-stats"><div><b>${targets}</b>个目标</div><div><b>${missing.length}</b>种缺口</div></div>
    ${missing.slice(0,3).map(m=>`<div class="gap"><span class="grow">${esc(itemName(m.id))}</span><b>缺 ${num(m.gap)}</b></div>`).join('')||`<p class="positive">材料已齐${view.plan.crafts.length?'，请按清单合成':''}。</p>`}
    <div class="lower">${tag(stockConfirmed?'已核对库存':'库存待核对',stockConfirmed?'good':'warm')}${goto('前往仓库','stock','box')}</div></div>`;
  const hero=`<div class="hero"><div class="hero-kicker"><span></span>今日方案</div><h2>${esc(title)}</h2><p>${esc(desc)}</p><div class="hero-bottom"><span>${icon('log',16)}${count} 项任务</span><span>${icon('bolt',16)}${d.mode==='off'?'0 理智':`≤ ${d.budget} 理智`}</span>${btn('作战设置','fight','tune','glass mini')}</div></div>`;
  const tasks=`<div class="card tasks">${heading('执行队列',tag(`已启用 ${count} / ${entries.length}`,'good'))}
    ${entries.map(([key,name,info,on])=>`<div class="task ${on?'':'inactive'}"><span class="task-icon ${key}">${icon(key,21)}</span><div class="grow"><b>${name}</b><p>${esc(info)}</p></div>${key==='fight'?btn('设置','fight','','link mini'):''}${switcher(key,on,name)}</div>`).join('')}
    <div class="lower">${d.mode==='off'?'<span>不使用理智药或源石</span>':btn('试算今日方案','project','plan','link')}${btn('签到选项','fight','calendar','link')}</div></div>`;
  const source=frame?`${esc(frameSource)} · ${esc(frame.observation.scene)}`:'等待读取画面';
  const connection=`<div class="card connection">${heading('游戏连接',goto('设置','settings','settings'))}
    <div class="connection-info">${frame?`<button class="thumb" data-act="showFrame"><img src="data:image/jpeg;base64,${frame.jpeg}" alt="最近识别到的游戏画面"></button>`:`<span class="device-icon">${icon(view.device.platform==='pc'?'monitor':'phone',26)}</span>`}
    <div class="grow"><b>${deviceLabel()}</b><p title="${esc(view.device.address)}">${view.installed?source:'首次使用需安装 MAA'}</p></div></div>
    ${view.installed?btn('扫描干员和仓库','run','scan','full','scan'):btn('配置识别引擎','page','next','full','settings')}</div>`;
  return `<div class="dash">${hero}${connection}${tasks}${goalsBody}</div>${view.history.length?`<div class="card recent">${heading('最近执行',goto('全部记录','history'))}${historyRows(3)}</div>`:''}`;
}
function historyRows(max) {
  const types={step:['已开始',''],done:['已结束','good'],error:['中断','bad'],stopped:['已停止','warm'],settled:['已结算','good'],finished:['已完成','good']};
  return view.history.slice(0,max).map(r=>`<div class="line log"><time>${time(r.at)}</time>${tag(...types[r.kind])}<span class="grow">${esc(r.text)}</span>${r.runs?`<small>${r.runs} 局 · ${r.spent} 理智</small>`:''}</div>`).join('');
}
function historyPage() {
  return `<div class="card">${heading('本机记录',tag(`${view.history.length} 条`),'保留最近 200 条任务与结算记录，理智为已核对局数的合计。')}${historyRows(200)||empty('log','尚无执行记录','识别画面或启动任务后，可在这里查看结果。',goto('返回今日调度','today','back'))}</div>`;
}
function fight() {
  const d=view.profile.daily, priority=new Set([...d.allowed,...view.plan.choices.map(s=>s.code)]);
  const codes=[...priority,...Object.keys(stages).filter(code=>!priority.has(code)).sort((a,b)=>a.localeCompare(b,'en',{numeric:true}))];
  const stageText=code=>`${code}　${stages[code].ap} 理智${stages[code].days.includes(String(view.plan.weekday))?'':'　常规关闭'}`;
  const preferred=new Map(view.plan.choices.map(s=>[s.code,itemName(s.item)]));
  modal('作战设置',`<div class="segments">${Object.entries(dailyModes).map(([key,name])=>`<label><input type="radio" name="mode" value="${key}" ${key===d.mode?'checked':''}><span>${name}</span></label>`).join('')}</div>
    <div id="fixed">${select('关卡（已解锁代理）','stage',codes.map(code=>[code,stageText(code)]),d.stage)}</div>
    <div id="goal"><div class="section-label">允许代理的关卡 <small id="allowedCount"></small></div>
    ${search('搜索关卡编号或建议材料')}<div class="stage-list">${codes.map(code=>`<label data-name="${esc(code+' '+(preferred.get(code)||''))}"><input type="checkbox" name="allowed" value="${code}" ${d.allowed.includes(code)?'checked':''}><b>${code}</b><span>${stages[code].ap} 理智</span><small>${esc(preferred.get(code)||'')}</small></label>`).join('')}<p class="no-results" hidden>未找到受支持的关卡。</p></div>
    <p class="hint">只勾选已三星通关且开启代理的关卡。当前材料的优选关卡排在前面。</p></div>
    <div id="limits"><div class="fields">${field('本次最多局数','maxRuns',d.maxRuns,100,1)}${field('本次理智预算','budget',d.budget,999)}</div>
    ${check('我已确认今日资源关卡全开（国服 04:00 失效）','allOpen',d.allOpenOn===view.gameDate)}</div>
    <div class="callout" id="planPreview"></div>
    <div class="section-label">奖励选项</div><div class="inline">${check('每日与每周任务','award',d.award)}${check('限时签到活动','signIn',d.signIn)}</div>
    <p class="hint">作战逐局执行，不使用理智药或源石。活动签到仅处理当前引擎支持的活动。</p>`,cancel()+submit('保存设置','saveFight'));
  const form=$('#dialogForm');
  let seq=0;
  async function preview(){
    const n=++seq, draft=fightDraft(),mode=draft.daily.mode;
    $('#fixed').hidden=mode!=='fixed';$('#goal').hidden=mode!=='goal';$('#limits').hidden=mode==='off';
    $('#allowedCount').textContent=`已选 ${draft.daily.allowed.length} 关`;
    if(!form.checkValidity()){ $('#planPreview').textContent='请核对局数和理智预算。';return; }
    const {plan}=await call('estimate',draft);
    if(n===seq&&form.isConnected)$('#planPreview').textContent=(plan.next?`第一局 ${plan.next}　`:'')+plan.reason;
  }
  setupSearch(form);
  form.addEventListener('input',event=>{if(event.target.type!=='search')preview();});
  preview();
}
function fightDraft() {
  const form=$('#dialogForm'),f=form.elements;
  const daily={...view.profile.daily,mode:f.mode.value,stage:f.stage.value,allowed:$$('[name=allowed]:checked',form).map(x=>x.value),maxRuns:amount(form,'maxRuns'),budget:amount(form,'budget'),allOpenOn:f.allOpen.checked?view.gameDate:null,award:f.award.checked,signIn:f.signIn.checked};
  return {...view.profile,daily};
}
async function project() {
  const result=await call('project');
  const rows=result.stages.map(row=>{
    const products=Object.entries(row.averageDrops).sort((a,b)=>b[1]-a[1]);
    return `<div class="line">${icon('fight')}<div class="grow"><b>${esc(row.code)} × ${row.runs} 局</b>
      <p>${products.map(([id,n])=>`${esc(itemName(id))} × ${n<.01?'&lt;0.01':num(+n.toFixed(2))}`).join('、')||'无规划内掉落样本'}</p></div>${tag(row.spent+' 理智')}</div>`;
  }).join('');
  const gaps=result.remaining;
  modal('试算今日方案',`<div class="stats projection">${[['预计局数',result.runs],['预计消耗',result.spent],['剩余预算',view.profile.daily.budget-result.spent],['剩余缺口',gaps.length+' 种']].map(([title,n])=>`<div><span>${title}</span><b>${n}</b></div>`).join('')}</div>
    <div class="section-label">各关预计总掉落 ${tag('仅试算，不操作游戏','good')}</div>
    ${rows}<div class="callout">${icon('info')}${esc(result.reason)}</div>
    ${gaps.length?`<div class="section-label">预计还需</div><div class="review-grid">${gaps.map(m=>`<div>${esc(itemName(m.id))}<b>${num(m.gap)}</b></div>`).join('')}</div>`:''}
    <p class="hint">按常规排期、已选关卡和本次预算推演，假定当前理智足够。历史平均掉落按关卡汇总，累计满一件才计入仓库。实际托管只会根据三星结算更新库存和下一局。</p>`,
    btn('未来七天','week','calendar','soft')+btn('调整作战','fight','tune')+btn('完成','close','','primary'),'wide');
}
async function week(){
  const opened=$('#dialogForm');
  const days=await call('week');
  if(!opened.isConnected||!$('#modal').open)return;
  const runs=days.reduce((v,d)=>v+d.plan.runs,0);
  const spent=days.reduce((v,d)=>v+d.plan.spent,0);
  const end=days.at(-1).plan.remaining;
  const date=d=>d.date.slice(5).replace('-','/');
  const complete=days.find(d=>!d.plan.remaining.length);
  const entries=days.map((d,i)=>{
    const p=d.plan;
    const stages=p.stages.map(s=>`${esc(s.code)} × ${s.runs}`).join('　');
    const before=i?days[i-1].plan.remaining:view.plan.missing;
    const after=new Map(p.remaining.map(m=>[m.id,m.gap]));
    const changes=before.filter(m=>m.gap>(after.get(m.id)||0)).map(m=>
      esc(itemName(m.id))+' 缺 '+num(m.gap)+' → '+num(after.get(m.id)||0));
    const added=p.remaining.filter(m=>!before.some(old=>old.id===m.id));
    if(added.length)changes.unshift('配方重算后需 '+added.map(m=>esc(itemName(m.id))).join('、'));
    const result=changes.length?changes.slice(0,2).join('　'):esc(p.reason);
    return `<div class="line day"><div><b>${date(d)}</b><small>${i?'周'+weekdays[d.weekday-1]:'今天'}</small></div>
      <div class="grow"><b>${stages||'无作战'}</b><p>${result}</p></div>
      <div class="day-total"><b>${p.spent} 理智</b><small>${p.remaining.length?'还差 '+p.remaining.length+' 种':'无材料缺口'}</small></div></div>`;
  }).join('');
  const stats=[['七天预计局数',runs],['总消耗',spent+' 理智'],['安排作战',days.filter(d=>d.plan.runs).length+' 天'],['七天后还差',end.length+' 种']];
  const summary=complete&&Object.keys(view.plan.costs).length?`按平均掉落，预计 ${date(complete)} 备齐材料。请按计划手动加工和培养。`:
    '按每天执行一次当前方案推算。预算与次数每天重置，未用预算不结转。';
  modal('未来七天',`<div class="stats projection">${stats.map(([label,n])=>`<div><span>${label}</span><b>${n}</b></div>`).join('')}</div>
    <div class="callout">${icon('calendar')}<span>${summary}</span></div>
    <div class="section-label">按国服 04:00 换日 ${tag('只做预测，不会定时运行','good')}</div>
    <div class="week">${entries}</div>
    ${end.length?`<div class="section-label">七天后预计还需</div><div class="review-grid">${end.map(m=>`<div>${esc(itemName(m.id))}<b>${num(m.gap)}</b></div>`).join('')}</div>`:''}
    <p class="hint">每天沿用 ${view.profile.daily.budget} 理智、最多 ${view.profile.daily.maxRuns} 局的设置，假定理智充足。每日列出部分缺口变化。根据预计库存重新比较合成与直刷后，所缺材料种类有时会增加。未计入未来活动、基建产出、手动消耗或额外奖励。</p>`,
    btn('今日试算','project','back')+btn('调整作战','fight','tune')+btn('完成','close','','primary'),'wide');
}
Object.assign(actionsMap,{
  fight,project,week,saveFight:()=>save(fightDraft(),'作战设置已保存'),
  toggle:key=>{
    const p=structuredClone(view.profile),d=p.daily;
    if(key==='fight'){
      if(d.mode==='off'){fight();$('#dialogForm input[value=fixed]').click();return;}
      d.mode='off';
    }else if(key==='award'&&(d.award||d.signIn))d.award=d.signIn=false;
    else d[key]=!d[key];
    return save(p,'');
  },
  refresh:async()=>{view=await call('refresh');render();}
});
call('init').then(result=>{
  ({catalog,stages,snapshot,version,view}=result);render();
}).catch(error=>{$('#page').textContent=`无法载入档案。${error.message}`;problem(error);});
