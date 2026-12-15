'use strict';

function portrait(id) {
  const op=catalog.operators[id];
  return `<span class="avatar rarity${op.rarity}" aria-hidden="true">${esc(op.job.slice(0,1))}</span>`;
}
function opRow(id,detail,action='editRoster') {
  const op=catalog.operators[id];
  return `<button type="button" class="operator" data-act="${action}" data-val="${id}" data-name="${esc([op.name,op.job,op.branch,op.position,...op.tags].join(' '))}" title="${esc([op.branch,op.position,...op.tags].join(' · '))}">${portrait(id)}<span class="grow"><b>${esc(op.name)}</b><small>${esc(detail)}</small></span>${icon('right',15)}</button>`;
}
function opSummary(p, op) {
  const skills=op.skills.length?[`技能 ${p.skill}`]:[];
  p.mastery.forEach((v,i)=>{if(v)skills.push(`${i+1} 技能专${v}`);});
  for (const mod of op.modules) if (p.modules[mod.id]) skills.push(`${mod.name} ${p.modules[mod.id]} 级`);
  return [levelText(p), ...skills].join(' · ');
}
function goalsPage() {
  const {goals,roster,materialGoals}=view.profile;
  const {costs,missing,crafts,choices,estimatedAp}=view.plan;
  const count=Object.keys(goals).length+Object.keys(materialGoals).length;
  if(!count)return `<div class="card welcome">${empty('target','从一个想练的干员开始','设定等级、专精或模组目标，系统会扣除库存，拆解配方，并计算可刷的关卡。',`<div class="inline">${btn('添加干员目标','pick','plus','primary','goal')}${btn('添加材料目标','material','box')}</div>`)}</div>
    <div class="card">${heading('规划依据')}${guideSteps()}</div>`;
  let rows=Object.entries(goals).map(([id,g])=>{
    const op=catalog.operators[id],current=roster[id];
    return `<div class="goal-row">${portrait(id)}<div class="grow"><b>${esc(op.name)}</b><p>${current?esc(opSummary(current,op)):'未录入练度，按精零 1 级估算'} ${icon('next',13)} <strong>${esc(opSummary(g,op))}</strong></p></div>${btn('当前练度','editRoster','','quiet mini',id)}${btn('调整','editGoal','edit','mini',id)}</div>`;
  }).join('');
  rows+=Object.entries(materialGoals).map(([id,n])=>`<div class="goal-row"><span class="avatar">${icon('box',19)}</span><div class="grow"><b>${esc(itemName(id))}</b><p>库存 ${num(view.profile.stock[id]||0)} · 额外备料 ${num(n)}</p></div>${btn('调整','material','edit','mini',id)}</div>`).join('');
  const metrics=[['需用龙门币',num((costs['4001']||0)+crafts.reduce((v,c)=>v+c.lmd,0))],['需用经验',num(costs.EXP||0)],['尚缺材料',`${missing.length} 种`],['单项理智估算合计',estimatedAp===null?'部分未计':num(estimatedAp)]];
  return `<div class="stats">${metrics.map(([label,n])=>`<div><span>${label}</span><b>${n}</b></div>`).join('')}</div>
    <div class="card">${heading('目标清单',btn('额外备料','material','plus','mini'))}${rows}</div>
    <div class="card">${heading('材料缺口',goto('核对仓库','stock','box'),view.profile.stockConfirmed?'已扣除共享库存。按全部关卡估算，托管只执行已勾选的关卡。':'库存尚未确认，缺口为预估。')}
    ${missing.length?`<div class="table-wrap"><table><thead><tr><th>材料</th><th>需要</th><th>已有</th><th>还差</th><th>优选关卡</th><th>预计理智</th></tr></thead><tbody>${missing.map(m=>`<tr><td>${esc(itemName(m.id))}</td><td>${num(m.needed)}</td><td>${num(m.owned)}</td><td><strong class="warn-text">${num(m.gap)}</strong></td><td>${m.bestStage?`<b class="mono">${m.bestStage}</b>`:unavailable(m.id)}</td><td>${m.expectedAp===null?'—':num(Math.ceil(m.expectedAp))}</td></tr>`).join('')}</tbody></table></div>`:`<p class="positive">材料已齐。${crafts.length?'请按下方顺序合成。':'可以在游戏内完成养成。'}</p>`}</div>
    ${crafts.length?`<div class="card">${heading('合成顺序',tag('手动加工'),'已计入加工费用，不假设额外副产品。')}${crafts.map((m,i)=>`<div class="line"><span class="index">${i+1}</span><div class="grow"><b>${esc(itemName(m.id))} × ${num(m.quantity)}</b><p>${Object.entries(catalog.recipes[m.id].parts).map(([k,n])=>`${esc(itemName(k))} × ${num(n*m.quantity)}`).join(' ＋ ')}${m.lmd?` ＋ ${num(m.lmd)} 龙门币`:''}</p></div>${tag(m.room)}</div>`).join('')}</div>`:''}
    <div class="card">${heading('关卡建议',btn('作战设置','fight','tune','mini'),view.plan.reason)}
      ${choices.length?`<div class="table-wrap"><table><thead><tr><th>关卡</th><th>优先材料</th><th>每局预计</th><th>单项预计局数</th><th>常规排期</th><th>托管范围</th></tr></thead><tbody>${choices.slice(0,10).map(c=>`<tr><td><b class="mono">${c.code}</b> · ${c.ap} 理智</td><td>${esc(itemName(c.item))}</td><td title="${c.samples?`${num(c.samples)} 局样本`:c.item==='4006'?'按单局下限估算':'按经验折算或关卡固定值'}">${+c.rate.toFixed(3)}</td><td>${num(c.expectedRuns)}</td><td>${tag(c.open?'开放':'关闭',c.open?'good':'')}</td><td>${c.allowed?'已勾选':btn('加入','allow','','link mini',c.code)}</td></tr>`).join('')}</tbody></table></div>`:''}
      <p class="muted">按历史掉落或固定值估算，采购凭证按每局 20 张计。单项合计未抵扣副掉落，执行时每局重算。关卡未解锁代理时请勿加入。</p></div>`;
}
function unavailable(id) {
  if(id==='32001')return '采购中心';
  if(id.startsWith('mod_'))return '模组资源';
  return '调整可用关卡';
}
function guideSteps() {
  return `<div class="guide">${[['scan','核对账号','识别干员和仓库，也可以手动录入。'],['target','设定目标','选择养成阶段或额外材料数量。'],['fight','按需作战','限定关卡和预算，刷够自动停。']].map(([i,title,body])=>`<div>${icon(i,23)}<b>${title}</b><p>${body}</p></div>`).join('')}</div>`;
}
function filterRows(input, root) {
  const search=input.value.trim().toLocaleLowerCase();
  let count=0;
  for(const el of $$('[data-name]',root)) {
    el.hidden=!el.dataset.name.toLocaleLowerCase().includes(search);
    if(!el.hidden)count++;
  }
  const emptyNote=$('.no-results',root);
  if(emptyNote)emptyNote.hidden=count>0;
}
function search(label) {
  return `<label class="search">${icon('search',17)}<input type="search" aria-label="${esc(label)}" placeholder="${esc(label)}" autocomplete="off"></label>`;
}
function setupSearch(root) {
  const input=$('input[type=search]',root);
  if(input)input.addEventListener('input',()=>filterRows(input,root));
}
function pick(kind) {
  const isGoal=kind==='goal', ops=catalog.operators;
  modal(isGoal?'选择养成对象':'录入干员',`${search('搜索干员名、职业、分支或标签')}<div class="op-grid picker">${operatorIds().map(id=>opRow(id,`${ops[id].rarity}★ ${ops[id].branch} · ${view.profile.roster[id]?levelText(view.profile.roster[id]):'未录入'}`,isGoal?'editGoal':'editRoster')).join('')}<p class="no-results" hidden>没有匹配的干员。</p></div>`,cancel(),'wide');
  setupSearch($('#modal'));$('#modal input').focus();
}
function editOperator(id,isGoal) {
  const op=catalog.operators[id];
  const current=view.profile.roster[id],goal=view.profile.goals[id];
  const selected=isGoal?goal:current;
  const p=structuredClone(selected||current||baseProgress());
  if(isGoal&&!goal) {
    const elite=op.caps.length-1;
    p.level=elite===p.elite?Math.max(p.level,Math.min(30,op.caps[elite])):elite===2?1:30;
    p.elite=elite;p.skill=op.upgrades.length+1;p.xp=0;
  }
  modal(`${isGoal?'养成目标':'当前练度'} · ${op.name}`,`
    <div class="operator-top">${portrait(id)}<div class="grow"><b>${esc(op.name)}　${op.rarity}★ ${op.job} · ${esc(op.branch)}</b><p>${esc([op.position,...op.tags].join(' · '))}</p></div>${tag(isGoal?(current?`当前 ${levelText(current)}`:'未录入，按初始练度计算'):'已拥有','good')}</div>
    <div class="fields three">${select('精英阶段','elite',op.caps.map((_,i)=>[i,['精零','精一','精二'][i]]),p.elite)}${field('等级','level',p.level,op.caps[p.elite],1)}${field('技能等级','skill',p.skill,op.upgrades.length+1,1)}
    ${isGoal?'':field('当前等级内经验','xp',p.xp,99999)}</div>
    ${op.skills.some(s=>s.costs.length)?`<div class="section-label">技能专精 <small>精二并达到技能 7 级后可选</small></div><div class="fields three">${op.skills.map((s,i)=>select(`${i+1} · ${s.name}`,'m'+i,Array.from({length:s.costs.length+1},(_,n)=>[n,n?'专精 '+n:'未专精']),p.mastery[i])).join('')}</div>`:''}
    ${op.modules.length?`<div class="section-label">模组 <small>需满足等级、信赖及解锁任务</small></div><div class="fields">${op.modules.map((m,i)=>select(`${m.name} · ${m.level} 级`,'u'+i,Array.from({length:m.costs.length+1},(_,n)=>[n,n?n+' 级':'未解锁']),p.modules[m.id]||0)).join('')}</div>`:''}
    <p class="hint">${isGoal?'目标只用于计算缺口。程序不会消耗材料升级干员。':'干员扫描读取精英阶段和等级。请按游戏内实际情况补全技能、专精与模组。'}</p>`,
    `${selected?btn('移除'+(isGoal?'目标':'记录'),'removeOp','bin','danger-text',`${isGoal?'goals':'roster'}:${id}`):''}<span class="grow"></span>${cancel()}${submit(isGoal?'保存目标':'保存练度',isGoal?'saveGoal':'saveRoster',id)}`);
  const f=$('#dialogForm').elements;
  function clamp() {
    const e=+f.elite.value;
    f.level.max=op.caps[e];
    f.skill.max=Math.min(op.upgrades.length+1,e===0?4:7);
    for (const field of [f.level,f.skill]) if(+field.value>+field.max) field.value=field.max;
    f.skill.disabled=!op.skills.length;
    const level=+f.level.value;
    if(f.xp){
      f.xp.max=level>=1&&level<op.caps[e]?catalog.experience[e][level-1]-1:0;
      f.xp.disabled=+f.xp.max===0;
      if(+f.xp.value>+f.xp.max) f.xp.value=0;
    }
    for(let i=0;i<3;i++)if(f['m'+i]) {
      f['m'+i].disabled=e!==2||+f.skill.value!==7;
      if(f['m'+i].disabled)f['m'+i].value='0';
    }
    op.modules.forEach((m,i)=>{
      f['u'+i].disabled=e!==2||level<m.level;
      if(f['u'+i].disabled)f['u'+i].value='0';
    });
  }
  for(const input of [f.elite,f.level,f.skill]) input.addEventListener('change',clamp);
  clamp();
}
async function saveOperator(id,group) {
  const p=structuredClone(view.profile),f=$('#dialogForm').elements;
  const record={elite:+f.elite.value,level:+f.level.value,xp:f.xp?+f.xp.value:0,skill:+f.skill.value,
    mastery:[0,1,2].map(i=>f['m'+i]?+f['m'+i].value:0),modules:{}};
  catalog.operators[id].modules.forEach((mod,i)=>{if(+f['u'+i].value)record.modules[mod.id]=+f['u'+i].value;});
  p[group][id]=record;
  await save(p,group==='goals'?'养成目标已更新':'干员练度已更新');
  if(group==='goals'&&page!=='goals')actionsMap.page('goals');
}
function material(id) {
  const all=Object.entries(catalog.items);
  modal('额外备料',`<p class="hint">这批材料会与干员养成所需数量相加。填 0 可移除备料目标。</p><div class="fields">${select('材料','item',all,id||'30012')}${field('目标数量','count',view.profile.materialGoals[id||'30012']||1,1000000000)}</div>`,cancel()+submit('保存备料','saveMaterial'));
  const f=$('#dialogForm').elements;
  const choice=f.namedItem('item');
  choice.addEventListener('change',()=>{f.count.value=view.profile.materialGoals[choice.value]||1;});
}
function rosterPage() {
  const roster=view.profile.roster,ids=operatorIds().filter(id=>id in roster);
  return `<div class="card">${heading(`已拥有 ${ids.length} 名`,btn('识别干员','run','scan','mini','roster'),'扫描可读取精英阶段与等级，技能、专精和模组需手动核对。')}
    ${ids.length?`${search('搜索干员名、职业、分支或标签')}<div class="op-grid">${ids.map(id=>opRow(id,`${catalog.operators[id].rarity}★ · ${levelText(roster[id])} · 技能 ${roster[id].skill}`)).join('')}<p class="no-results" hidden>没有匹配的干员。</p></div>`:empty('person','还没有干员记录','打开游戏主界面后扫描，或先录入几名常用干员。',btn('手动录入','pick','plus','primary','roster'))}</div>`;
}
function stockPage() {
  const {stock,stockConfirmed,lastDepot}=view.profile;
  const gaps=Object.fromEntries(view.plan.missing.map(x=>[x.id,x.gap]));
  const items=Object.keys(catalog.items).sort((a,b)=>Number(b in gaps)-Number(a in gaps)||Number(b in stock)-Number(a in stock));
  return `<div class="card warehouse">${heading('本地库存',`<div class="inline">${btn('导入 JSON','import','','mini','stock')}${btn('识别仓库','run','scan','mini','depot')}</div>`,lastDepot?`最近导入或扫描于 ${time(lastDepot)}`:'可手动录入、导入物品数量 JSON、读取本地截图或扫描游戏。')}
    <div class="stock-tools">${search('按材料名称筛选')}${tag(stockConfirmed?'库存已核对':'请核对库存',stockConfirmed?'good':'warm')}${btn('保存并确认库存','saveStock','check','primary')}</div>
    <p class="hint">未填写的物品按 0 计算。作战记录会折算为经验。请在使用材料后重新扫描。</p>
    <div class="stock-grid">${items.map(id=>`<label class="stock-item" data-name="${esc(itemName(id))}"><span class="grow"><b>${esc(itemName(id))}</b>${gaps[id]?`<small class="warn-text">缺 ${num(gaps[id])}</small>`:''}</span><input type="number" data-item="${id}" aria-label="${esc(itemName(id))}" min="0" max="1000000000" placeholder="0" value="${stock[id]??''}"></label>`).join('')}<p class="no-results" hidden>没有匹配的材料。</p></div></div>`;
}
function advicePage() {
  const {roles,suggestions,squad}=view.advice;
  if(!squad.length)return `<div class="card welcome">${empty('team','先录入常用干员','根据职业覆盖、等级和技能，找出常规推图队伍的空缺。',goto('前往干员档案','roster','person'))}</div>`;
  return `<div class="split"><div class="card">${heading('常规队伍覆盖',tag('按已有练度'),'以精一、技能 4 级为基础线。条形显示各职业已达标人数。')}
    ${roles.map(r=>`<div class="role-row"><b>${r.job}</b><div class="meter"><i style="width:${Math.min(100, r.ready/r.desired*100)}%"></i></div><span>${r.ready} / ${r.desired}</span><small>${r.members.slice(0,2).map(i=>esc(catalog.operators[i].name)).join('、')||'暂无记录'}</small></div>`).join('')}</div>
    <div class="card">${heading('优先补强',goto('养成计划','goals'), '根据现有练度与培养成本，优先补齐薄弱职业。')}
    ${suggestions.length?suggestions.map(s=>`<div class="recommend"><div class="inline">${portrait(s.id)}<div class="grow"><b>${esc(catalog.operators[s.id].name)}</b><p>建议 ${levelText(s.target)} · 技能 ${s.target.skill}</p></div>${btn(s.id in view.profile.goals?'已有目标':'加入计划',s.id in view.profile.goals?'editGoal':'recommend','','mini',s.id)}</div><p>${esc(s.reason)}</p></div>`).join(''):`<p>现有干员中没有需要优先补齐的基础练度。缺少职业时可考虑借用支援干员。</p>`}</div></div>
    <div class="card">${heading('能力覆盖',tag('按干员标签'),'查看已达到基础线的干员和可培养人选。标签只反映部分能力，点选名字可核对练度或添加养成目标。')}
    <div class="capabilities">${view.advice.capabilities.map(c=>`<div><div class="line"><b class="grow">${c.tag}</b>${tag(c.ready.length?`${c.ready.length} 人达标`:c.other.length?'可培养':'暂无',c.ready.length?'good':c.other.length?'warm':'')}</div>
      ${c.ready.slice(0,3).map(id=>btn(catalog.operators[id].name,'editRoster','','link mini',id)).join(' ')||(!c.other.length?'<small>可考虑支援干员</small>':'')}
      ${c.other.slice(0,2).map(id=>btn('培养 '+catalog.operators[id].name,'editGoal','','mini',id)).join(' ')}</div>`).join('')}</div></div>
    <div class="card">${heading('常规编队参考',tag(`${squad.length} / 12`),'优先选各职业中练度较高者，剩余空位按练度补充。请按地图调整阻挡、对空、法伤与机制需求。')}<div class="op-grid">${squad.map(id=>opRow(id,`${catalog.operators[id].branch} · ${levelText(view.profile.roster[id])}`)).join('')}</div></div>`;
}
function pullsPage() {
  const p=view.profile.pulls;
  return `<div class="split pulls"><form class="card" id="pullForm">${heading('寻访预算',tag('只做分析','good'),'仅计算当前卡池可用的合成玉和寻访券。')}
    ${select('目标六星','target',[['','暂不指定'],...operatorIds().filter(id=>catalog.operators[id].rarity===6).map(id=>[id,`${catalog.operators[id].name}　${catalog.operators[id].job}${id in view.profile.roster?' · 已拥有':''}`])],p.target)}
    ${select('卡池规则','pool',[['single','限时标准 · 单六星 UP（定向选调未用）'],['custom','自定义目标占比 · 不计额外保底']],p.pool)}
    <div class="fields">${field('合成玉','orundum',p.orundum,60000000)}${field('寻访券折合抽数','tickets',p.tickets,100000)}${field('想要预留的抽数','reserve',p.reserve,200000)}${field('连续未出六星','pity',p.pity,98)}${field('本池连续未出目标','misses',p.misses,248)}${field('目标占六星概率（%）','share',p.share,100,1)}</div>
    ${btn('保存预算','savePulls','check','primary')}</form><div class="card" id="odds">${odds(view.advice)}</div></div>
    <div class="card fine"><b>计算范围</b><p>标准单 UP 按基础六星概率 2%、连续 50 抽未出后逐抽加 2 个百分点、目标占六星 50% 计算。连续 150 抽未获目标后，下一个六星才是定向目标。选调已使用时请用自定义占比。自定义模式沿用六星递增规则，不含兑换、赠送、限定或联动保底。不同卡池的垫抽请按游戏说明填写。</p></div>`;
}
function targetFit(fit,target) {
  if(!fit||!Object.keys(view.profile.roster).length)return '';
  const op=catalog.operators[target];
  const peers=fit.sameBranch.map(id=>`${catalog.operators[id].name}（${levelText(view.profile.roster[id])}）`).join('、');
  return `<div class="fit"><b>${esc(op.name)}　·　${esc(op.branch)}</b>
    <p>已有同分支干员　${esc(peers||'暂无其他记录')}</p><p>当前达标干员未覆盖的标签　${esc(fit.newTags.join('、')||'无')}</p>
    <p class="hint">按精一且技能 4 级统计。分支和标签无法反映全部技能机制。</p></div>`;
}
function odds(advice,target=view.profile.pulls.target) {
  const f=advice.forecast;
  const curve=key=>'M0 152 '+f.curve.map(v=>`L${v.pulls} ${152-148*v[key]}`).join(' ');
  const mark=Math.min(300,f.available);
  return `${heading('预算内获得概率',tag(`可用 ${num(f.available)} 抽`,'good'),`共有 ${num(f.total)} 抽${f.available>600?'，按前 600 抽测算':''}`)}
    <div class="odds-list"><div><span>目标干员</span><strong>${pct(f.target)}</strong></div><div><span>至少一名六星</span><strong>${pct(f.anySix)}</strong></div></div>
    <div class="chart"><svg viewBox="-1 0 303 161" preserveAspectRatio="none" role="img" aria-label="前 300 抽获得概率曲线"><path d="M0 4H300 M0 78H300 M0 152H300" fill="none" stroke="#dce5e9" stroke-dasharray="3 3"/><path d="${curve('anySix')}" fill="none" stroke="#98afbf" stroke-width="2"/><path d="${curve('target')}" fill="none" stroke="#078473" stroke-width="2.5"/>${mark?`<path d="M${mark} 0V152" stroke="#c48737" stroke-dasharray="3 3"/>`:''}</svg><div class="chart-axis"><span>0 抽</span><span>100</span><span>200</span><span>300 抽</span></div></div>
    <p>目标概率达到 50% 约需 ${f.median??'超过 600'} 抽，达到 90% 约需 ${f.high??'超过 600'} 抽。</p>
    <div class="callout">${icon('info')}<span>${esc(advice.pullAdvice)}</span></div>${targetFit(advice.fit,target)}`;
}
function readPulls(){
  const form=$('#pullForm'),f=form.elements;
  const p={target:f.target.value,pool:f.pool.value};
  for(const name of ['orundum','tickets','reserve','pity','misses','share'])p[name]=amount(form,name);
  return p;
}
function bindPulls() {
  const form=$('#pullForm');
  let version=0;
  const update=async()=>{
    const seq=++version,f=form.elements,custom=f.pool.value==='custom';
    f.misses.closest('label').hidden=custom;f.share.closest('label').hidden=!custom;
    if(!form.checkValidity())return;
    try {
      const {advice}=await call('estimate',{...view.profile,pulls:readPulls()});
      if(seq===version&&form.isConnected)$('#odds').innerHTML=odds(advice,f.target.value);
    }catch(error){if(seq===version&&form.isConnected)$('#odds').textContent=error.message;}
  };
  form.addEventListener('input',update);
  form.onsubmit=e=>e.preventDefault();update();
}
Object.assign(actionsMap,{
  pick,material,editRoster:id=>editOperator(id,false),editGoal:id=>editOperator(id,true),
  saveGoal:id=>saveOperator(id,'goals'),saveRoster:id=>saveOperator(id,'roster'),
  removeOp:key=>{
    const [group,id]=key.split(':');
    modal('确认移除',`<p>从${group==='goals'?'养成计划':'已拥有列表'}中移除${esc(catalog.operators[id].name)}？游戏内数据不会改变。</p>`,cancel()+submit('确认移除','deleteOp',key));
  },
  deleteOp:key=>{const [group,id]=key.split(':'),p=structuredClone(view.profile);delete p[group][id];return save(p,'已移除');},
  saveMaterial:()=>{
    const f=$('#dialogForm').elements,p=structuredClone(view.profile);
    const id=f.namedItem('item').value;
    if(+f.count.value)p.materialGoals[id]=+f.count.value;
    else delete p.materialGoals[id];
    return save(p,'备料目标已保存').then(()=>actionsMap.page('goals'));
  },
  saveStock:()=>{
    const stock={};
    for(const el of $$('[data-item]')){
      if(!el.validity.valid){
        const search=$('.stock-tools input');
        search.value='';filterRows(search,$('.warehouse'));
        el.reportValidity();return;
      }
      if(el.value!=='')stock[el.dataset.item]=el.valueAsNumber;
    }
    return save({...view.profile,stock,stockConfirmed:true},'已核对库存，计划已重算');
  },
  recommend:id=>{
    const p=structuredClone(view.profile);
    p.goals[id]=view.advice.suggestions.find(s=>s.id===id).target;
    return save(p,'已加入养成计划');
  },
  allow:code=>{
    const p=structuredClone(view.profile);
    p.daily.allowed.push(code);return save(p,`已将 ${code} 加入可用代理关卡`);
  },
  savePulls:()=>{if($('#pullForm').reportValidity())return save({...view.profile,pulls:readPulls()},'预算已保存');}
});
