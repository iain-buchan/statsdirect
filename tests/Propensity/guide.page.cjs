// The page of Propensity Scores and Regression in a real browser, with a stand-in for StatsDirect at the worksheet and
// report boundary. Every choice goes through a control of the page, never through its state. This file runs the weighting
// path and the rules of the six steps; matching.page.cjs runs the matching path through the same helper.
// Needs a Playwright package and the installed Microsoft Edge:
//   STATSDIRECT_PLAYWRIGHT_PATH=<folder of playwright-core> node guide.page.cjs
// Without the variable the checks are skipped, as the Graphical Model Designer page checks are.
// STATSDIRECT_PROPENSITY_PICTURES=<folder> keeps a picture of each step there.
if(!process.env.STATSDIRECT_PLAYWRIGHT_PATH){console.log('SKIP Propensity page checks: STATSDIRECT_PLAYWRIGHT_PATH names no Playwright package');process.exit(0)}
const {chromium}=require(process.env.STATSDIRECT_PLAYWRIGHT_PATH), assert=require('node:assert/strict');
const {join}=require('node:path'),fs=require('node:fs');
const get=f=>fs.readFileSync(join(__dirname,'../../StatsDirectUI/Propensity',f),'utf8');
const rows=fs.readFileSync(join(__dirname,'fixtures/lalonde.csv'),'utf8').trim().split(/\r?\n/).slice(1).map(x=>x.split(','));
const columns=["Training ID","Training","Age (training)","Education","Race (training)","Married","No diploma","Earnings 1974","Earnings 1975","Earnings 1978"].map((name,i)=>({
 name,letter:"C"+String.fromCharCode(74+i),values:rows.map(v=>[0,4].includes(i)?v[i]:+v[i])
}));
const sheet={type:'sheet',book:'Example workbook',sheet:'Regression',columns,example:true};
const mock='<script>let receive;window.sent=[];window.chrome.webview={addEventListener:(t,f)=>receive=f,postMessage:m=>window.sent.push(m)};window.inject=m=>receive({data:m});</script>';
let html=get('index.html').replace('<link rel="stylesheet" href="style.css">',()=>'<style>'+get('style.css')+'</style>'+mock);
for(const f of ['app.js','engine.js'])html=html.replace('<script src="'+f+'"></script>',()=>'<script>'+get(f)+'</script>');

// The host is stubbed only at the worksheet / report boundary. Every choice
// below goes through a visible UI control, never through model state.
const baselines=['CL','CM','CN','CO','CP','CQ','CR'];
async function run(test) {
 let n=0;
 const b=await chromium.launch({channel:'msedge',headless:true,args:['--no-first-run','--disable-background-networking']});
 const p=await b.newPage({viewport:{width:1104,height:770},offline:true});
 try {
  const errors=[];
  p.on('pageerror',err=>errors.push(err.message));
  p.on('request',request=>errors.push('Unexpected request '+request.url()));
  p.setDefaultTimeout(3000);
  const q=s=>p.locator(s),c=s=>q(s).click(),sel=(s,v)=>q(s).selectOption(v),read=s=>q(s).innerText();
  const pic=async name=>{if(process.env.STATSDIRECT_PROPENSITY_PICTURES)await p.screenshot({path:join(process.env.STATSDIRECT_PROPENSITY_PICTURES,name+'.png')})};
  const check=(a,label)=>{assert.ok(a,label);console.log('PASS '+(++n)+' '+label)};
  const narrowTables=async(name,expectWide=false)=>{
   const size=p.viewportSize(),top=await q('main').evaluate(m=>m.scrollTop);
   for(const width of [320,420]){
    await p.setViewportSize({width,height:760});
    const result=await p.evaluate(async()=>{
     const main=document.querySelector('main');
     // the boxes are looked at after the page has been laid out in its new size
     await new Promise(done=>requestAnimationFrame(()=>requestAnimationFrame(done)));
     const tables=[...main.querySelectorAll('table')].filter(t=>t.offsetWidth);
     const before=document.activeElement;
     const keyboard=[...main.querySelectorAll('.tableScroll')].filter(box=>box.clientWidth).every(box=>{
      const wide=box.scrollWidth>box.clientWidth;
      if(wide)box.focus({preventScroll:true});
      return wide?box.getAttribute('tabindex')==='0'&&document.activeElement===box&&!!box.getAttribute('aria-label'):!box.hasAttribute('tabindex')&&!box.hasAttribute('role');
     });
     before.focus({preventScroll:true});
     if(before===document.body)document.activeElement.blur();
     let wide=0;
     const visible=tables.every(t=>{
      const box=t.parentElement;
      if(t.offsetWidth>box.clientWidth){
       if(!['auto','scroll'].includes(getComputedStyle(box).overflowX))return false;
       box.scrollLeft=box.scrollWidth;
       if(!box.scrollLeft||t.getBoundingClientRect().right>box.getBoundingClientRect().right+1)return false;
       ++wide;box.scrollLeft=0;
      }
      return t.getBoundingClientRect().left>=0;
     });
     tables.find(t=>t.offsetWidth>t.parentElement.clientWidth)?.querySelector('th').scrollIntoView({block:'center'});
     return {ok:tables.length>0&&visible&&main.scrollWidth<=main.clientWidth+1&&document.body.scrollWidth<=innerWidth,wide,keyboard};
    });
    check(result.ok&&(!expectWide||result.wide>0),name+' tables fit or scroll locally to the final column at '+width+' px');
    check(result.keyboard,name+' tables that scroll, and no others, can be reached by keyboard at '+width+' px');
    await pic(name+'-'+width);
   }
   await p.setViewportSize(size);await q('main').evaluate((m,y)=>m.scrollTop=y,top);
  };
  const count=()=>n;
  const inject=data=>p.evaluate(d=>window.inject(d),data),last=()=>p.evaluate(()=>window.sent.at(-1));
  const next=()=>c('#next'),to=i=>c('nav [data-step="'+i+'"]');
  const stage=async()=>Number(await q('nav [aria-current]').getAttribute('data-step'));
  const guard=async(i,label)=>{
   if(!await q('#next').isDisabled())await next();
   check(await stage()===i&&await q('#run,#editScript').count()===0&&
       (await q('#next').isDisabled()||await q('#notice').isVisible()),label);
  };
  const column=k=>c('#pool [data-column="'+k+'"]'),bound=role=>q('[data-role="'+role+'"]').getAttribute('data-bound');
  const use=async letters=>{
   const before=await p.evaluate(()=>window.sent.length);
   await c('#useSelection');
   assert.equal((await last()).type,'selection');
   assert.equal(await p.evaluate(()=>window.sent.length),before+1);
   await inject({type:'selection',letters});
  };
  const pick=async({a='CK',y='CS',vars=baselines,id='CJ'}={})=>{
   await column(a);await column(y);
   for(const k of vars)await column(k);
   if(id){await c('[data-role="id"]');await column(id)}
   await next();
  };
  const code=async(event='')=>{
   await sel('#treated','1');await sel('#scale',event?'binary':'continuous');
   if(event)await sel('#event',event);
   await c('#detect');await next();
  };
  const design=async(method,target='ATT')=>{
   await c('#'+method);
   await c('[name=target][value="'+target+'"]');
   await c('#confirmStudy');
  };
  const fit=async(method,options={},event='',target='ATT')=>{
   await pick(options);await code(event);await design(method,target);await next();
   await c('#allLinear');
   if(method==='match'){await sel('#order','largest');await c('#noCaliper')}
   await next();
  };
  const review=async()=>{await c('#tab1');await c('#accept');await next()};
  const found=async(s,re)=>re.test(await read(s));
  const fresh=async(sample=sheet)=>{await inject({type:'reported',message:'Added'});await inject(sample)};
  await p.setContent(html);
  // Count real outcome calculations. Preparing an editable script must never trigger one.
  await p.evaluate(()=>{
   const engine=window.IPW;
   window.effectCount=0;
   window.IPW=Object.freeze({...engine,effect(...args){window.effectCount++;return engine.effect(...args)}});
  });
  check((await last()).type==='load'&&await p.evaluate(()=>window.sent.length===1),'only local worksheet requested at start');
  await inject(sheet);
  await test({p,q,c,sel,read,pic,narrowTables,check,count,inject,last,next,to,stage,guard,column,bound,use,pick,code,design,fit,review,found,fresh,sheet,rows,columns,baselines});
  check(!errors.length,'no browser exceptions or external requests '+errors.join(' '));
  console.log(n+' checks passed');
 }catch(err){
  console.error((await p.locator('body').innerText()).slice(-1200));
  throw err;
 }finally{await b.close()}
}
module.exports=run;

if(require.main===module)run(async({p,q,c,sel,read,pic,narrowTables,check,inject,last,next,to,stage,guard,column,bound,use,pick,code,design,fit,review,found,fresh,sheet,rows,columns,baselines})=>{
 const blank=async()=>await stage()===0&&await q('[data-role][data-bound=""]').count()===4&&
      !await q('#reset,#blank,#treated,#scale,#match,#weight,#run,#design,#editScript').count();
 check(await blank(),'all roles start empty without a pre-filled example, even in Regression');
 check(await p.title()==='Propensity Scores and Regression'&&await found('#source',/Propensity Scores and Regression/),'exact analysis title');
 check(await q('#pool [data-column]').count()===columns.length,'workbook headings selectable on opening');
 const original=structuredClone(sheet);original.example=false;
 original.columns=[
   {letter:'A',name:'Training',values:columns[1].values},
   {letter:'B',name:'Outcome',values:columns[9].values},
   {letter:'C',name:'Score',values:columns[2].values},
   {letter:'D',name:'Score',values:columns[3].values}
 ];
 const shifted=structuredClone(original);
 shifted.columns[2].letter='D';shifted.columns[3].letter='E';
 const single=structuredClone(original);single.columns[2].name='Other';
 await inject(original);await column('A');await column('B');await use(['C','D']);
 check(await stage()===0&&await found('#notice',/Baseline columns C and D.*same heading/),'duplicate baseline headings flagged immediately at Variables');
 await pic('duplicate-heading');await guard(0,'duplicate baseline headings prevent entering Coding');
 await c('[data-remove="C"]');await next();
 check(await stage()===1,'removing the duplicate allows the intended baseline variable');
 for(const [before,after,label] of [[original,shifted,'moving a duplicate'],[original,single,'removing a duplicate'],[single,original,'introducing a duplicate']]){
   await inject(before);await column('A');await column('B');await column('D');
   check(await bound('baseline')==='D','explicit selection by letter before '+label);
   await inject({type:'stale'});await c('#reload');await inject(after);
   check(await blank()&&await found('#notice',/duplicated/),label+' requires explicit reselection on reload');
 }
 await inject(sheet);
 check(await q('nav [data-step="4"]').isDisabled()&&await q('nav [data-step="5"]').isDisabled(),'balance and outcome stages inaccessible initially');
 await pic('variables');
 await guard(0,'empty variable set rejected');
 await p.keyboard.press('F1');check((await last()).type==='help','F1 requests native help');
 check(await blank(),'reading help does not assign variables');
 await c('#pick');
 check((await last()).type==='pick'&&(await last()).role==='exposure','picker requests treatment column explicitly');
 await inject({type:'cancelled'});
 check(await blank()&&await q('#pick').isEnabled(),'cancelling worksheet selection leaves everything blank');
 const mixed=structuredClone(sheet);mixed.columns.unshift({letter:'A',name:'Other study',values:columns[1].values});
 await inject(mixed);await column('A');await column('CS');await column('CL');await guard(0,'different example studies kept separate');
 await inject(sheet);
 await c('#useSelection');
 check((await last()).type==='selection','explicit request for the current workbook selection');
 await inject({type:'error',message:'Select columns on the original worksheet.'});
 check(await blank()&&await found('#notice',/original worksheet/),'selection errors leave every role empty');
 await use(['CK','CS']);
 check(!await bound('exposure')&&!await bound('outcome')&&await q('#notice').isVisible(),'multi-column selection cannot silently assign a single role');
 await q('#search').fill('earnings');check(await q('#pool [data-column]').count()===3&&await blank(),'filtering headings leaves all roles empty');
 await q('#search').fill('ck');check(await q('#pool [data-column]').count()===1&&await q('#pool [data-column="CK"]').isVisible(),'find a column by letter');
 await q('#pool [data-column="CK"]').press('Enter');
 check(await bound('exposure')==='CK'&&await bound('outcome')==='','keyboard selection assigned to treatment only');
 check(!await q('#search').inputValue()&&await q('[data-column="CK"]').isDisabled()&&await q('#pool [data-column]').count()===columns.length,'search cleared and assigned column disabled');
 await guard(0,'outcome required');
 await c('#pick');
 check((await last()).type==='pick'&&(await last()).role==='outcome','picker requests the current outcome role');
 await inject({type:'selection',letters:['CS']});
 check(await bound('outcome')==='CS','explicit picker result assigned as outcome');
 await guard(0,'at least one baseline variable required');
 await use(['CL','CK','CM']);
 check(!await bound('baseline')&&await bound('exposure')==='CK'&&await found('#notice',/already assigned/),'conflicting column in baseline selection rejects entire range');
 await use(['CL','ZZ','CM']);
 check(!await bound('baseline')&&await found('#notice',/heading/),'missing column in baseline selection rejects entire range');
 await use(baselines);
 check(await bound('baseline')===baselines.join(',')&&!await bound('id'),'explicit range of seven baseline variables preserves order and leaves ID optional');
 await c('[data-remove="CR"]');
 check(await bound('baseline')===baselines.slice(0,-1).join(',')&&await q('[data-column="CR"]').isEnabled(),'remove one baseline and make it available again');await column('CR');
 await c('[data-role="id"]');await use(['CJ']);
 check(await bound('id')==='CJ'&&await bound('baseline')===baselines.join(','),'identifier selected separately');
 await pic('variables-assigned');await next();
 check(await stage()===1&&!await q('#treated').inputValue()&&!await q('#scale').inputValue(),'no default treatment code or outcome type');
 check((await Promise.all(baselines.map(k=>q('#type'+k).inputValue()))).every(x=>!x),'baseline types are initially unassigned');
 await guard(1,'unknown coding rejected');
 await sel('#treated','1');await guard(1,'outcome type required');
 await sel('#scale','continuous');await guard(1,'baseline types required');
 await c('#detect');
 check(await q('#typeCN').inputValue()==='factor'&&await q('#typeCO').inputValue()==='factor'&&await q('#typeCP').inputValue()==='factor','requested coding suggestions detect categories');
 await pic('coding');await next();
 check(await stage()===2&&await found('main',/614/),'complete cohort after coding');
 check(!await q('[name=method]:checked,[name=target]:checked').count()&&!await q('#confirmStudy').isChecked(),'no preselected method, target or assumptions');
 await guard(2,'study decisions required');
 await c('#weight');check(!await q('[name=target]:checked').count(),'choosing weighting does not choose a population');
 await guard(2,'target population required');
 await q('[name=target][value=ATT]').press('Space');
 for(const value of ['ATT','ATE','ATO']){
   if(value!=='ATT')await p.keyboard.press('ArrowDown');
   check(await p.evaluate(v=>document.activeElement.matches('[name=target]:checked')&&document.activeElement.value===v,value),'target selection retains keyboard focus on '+value);
 }
 await pic('target-keyboard');await p.keyboard.press('ArrowDown');await guard(2,'assumptions require confirmation');
 await c('#confirmStudy');await pic('study');await next();
 check(await stage()===3&&!await q('#termCL').inputValue()&&!await q('#termCM').inputValue(),'no default functional forms');
 await guard(3,'continuous terms require explicit specification');
 await c('#allLinear');check(await q('#termCL').inputValue()==='linear','linear age explicitly requested');await pic('model');
 await c('main details summary');check((await read('main')).includes('black')&&(await read('main')).includes('hispan, white'),'reference levels before fitting');await next();await pic('balance');
 check((await read('main')).includes('99.8')&&(await read('main')).includes('0.396'),'ESS and under 25');
 check(await q('#accept').count()===0&&await q('#run,#editScript').count()===0,'regression and script gated before review');
 await c('#tab2');check((await read('main')).includes('67.4%')&&!(await read('body')).includes('1,214.07'),'proportions and no outcome');
 await narrowTables('weighted-means',true);
 await q('#next').press('Enter');check((await read('main')).includes('0.80')&&(await read('main')).includes('3.743'),'weight and overlap detail');
 check(await q('#tab1:focus[aria-pressed=true]').count()===1,'Review overlap places focus on the active weighting tab');
 await pic('overlap');check(await q('#next').isDisabled()&&!await q('#editScript').count(),'explicit review required before editing');
 await c('main details summary');check((await read('main details')).includes('3.7432')&&await q('main details tbody tr').count()===10,'largest weights and aligned row numbers');
 await narrowTables('weighted-overlap',true);
 await c('#accept');await c('#revise');await sel('#termCL','quadratic');await next();
 check((await read('main')).includes('54.5')&&await q('#accept').count()===0,'age squared and review reset');
 await c('#revise');await sel('#termCL','spline');await next();await c('#tab3');await pic('compare');
 check((await read('main')).includes('47.6')&&await q('[data-recall]').count()===3,'spline comparison');
 await c('[data-recall="0"]');check((await read('main')).includes('99.8'),'restore linear');
 await review();await pic('review');check(!(await read('body')).includes('1,214.07'),'review before outcome');
 check(await q('#editScript').isVisible()&&await read('#editScript')==='Edit R script…'&&await q('#editScript + #run.primary').isVisible(),'editable script beside primary Run');
 check(await found('main',/analysis data/i)&&await found('main',/Continue in R/),'local script data and report replay explained');
 const sentBefore=await p.evaluate(()=>window.sent.length);
 await q('#editScript').press('Enter');
 const edit=await last();
 check(edit.type==='editScript'&&edit.spec.includeEffect&&edit.spec.rows.length===614&&!edit.html&&
    !JSON.stringify(edit).includes('NSW1')&&!JSON.stringify(edit).includes('9930.046'),'keyboard edit sends design only, no HTML, identifiers or outcome values');
 check(await q('#editScript').isDisabled()&&await q('#run').isDisabled()&&await q('#back').isDisabled(),'no overlapping request during script preparation');
 await inject({type:'error',message:'Script unavailable'});
 check(await stage()===5&&await found('#notice',/Script unavailable/)&&await q('#editScript').isEnabled()&&await q('#run').isEnabled(),'editor refusal retains reviewed design and enables retry');
 await c('#editScript');await inject({type:'reported',message:'R script opened in a separate tab.'});
 check(await stage()===5&&await q('#run').isEnabled()&&await q('#editScript').isEnabled()&&
    await p.evaluate(n=>window.sent.length===n+2&&window.effectCount===0, sentBefore),'return from editing retains the guide, no report or outcome calculated');
 await c('#run');let a=await last();
 check(JSON.stringify(edit.spec)===JSON.stringify(a.spec)&&await p.evaluate(()=>window.effectCount===1),'Run uses the same design and calculates the outcome once');
 check(a.type==='report'&&a.spec.includeEffect&&a.spec.rows.length===614&&a.html.includes('1,214.07')&&a.html.includes('2,778.43'),'regression to report');
 check(!a.html.includes('NSW1')&&!a.html.includes('<button')&&!a.html.includes('9930.046'),'no observations or commands in report body');
 await inject({type:'error',message:'Try again'});check(await q('#run').isEnabled()&&(await read('#notice')).includes('Try again'),'report refusal preserves result');
 await c('#back');await c('#design');a=await last();check(!a.spec.includeEffect&&!a.html.includes('1,214.07'),'design only');
 await fresh();await fit('weight',{},'','ATE');await review();await c('#run');
 check((await last()).spec.target==='ATE','ATE available');
 await fresh();await pick();await code();await design('weight','ATO');await next();await c('#allLinear');await sel('#left','CL');await guard(3,'half interaction rejected');
 await sel('#right','CM');await next();await review();await c('#run');
 check((await last()).spec.target==='ATO'&&(await last()).spec.interaction.join()==='0,1','overlap weights and interaction');
 // Adding a common offset to every age must not round away the pre/post differences.
 const offset=structuredClone(sheet);offset.example=false;offset.columns[2].name='Age';
 const ageDifferences=async()=>{
   await fresh(offset);await fit('weight',{vars:['CL','CO']});
   await sel('#measure',{label:'Age'});
   return q('main table tbody tr td:nth-child(4)').allInnerTexts();
 };
 const ages=await ageDifferences();
 offset.columns[2].values=offset.columns[2].values.map(v=>2**50+v);
 const shiftedAges=await ageDifferences();
 check(ages.length===2&&ages[0]==='-2.21'&&ages.join()===shiftedAges.join(),'balance inspector retains both differences with a large common offset');
 await sel('#measure',{label:'Married = 1'});
 check(await found('main table',/-32\.4 pp/),'binary balance differences stay in percentage points');
 const dup=structuredClone(sheet);dup.columns[0].values[10]='NSW1';await fresh(dup);await pick();await code();await design('weight');await guard(2,'repeated IDs stopped');
 check(await found('#notice',/more than once|repeat|duplicate/i)||await found('main',/more than once|repeat|duplicate/i),'duplicate ID explained');
 const x=structuredClone(sheet);x.columns[9].values[0]=null;await inject(x);await pick();await code();await design('weight');await guard(2,'exclusions need separate confirmation');
 check(await found('main',/613/)&&!await q('#exclusions').isChecked(),'exclusions explicit');
 await c('#exclusions');await next();await c('#allLinear');await next();await review();
 await to(2);await c('#exclusions');
 check(await q('nav [data-step="4"]').isDisabled()&&await q('nav [data-step="5"]').isDisabled(),'revoking exclusions prevents direct navigation to balance or outcome');
 await guard(2,'revoked exclusions prevent proceeding');
 const beforeReapproval=await p.evaluate(()=>window.sent.length);
 await c('#exclusions');await next();await next();await c('#tab1');
 check(!await q('#accept').isChecked()&&await q('#next').isDisabled()&&!await q('#editScript,#design:disabled,#run').count()&&
    await p.evaluate(()=>window.sent.length)===beforeReapproval,'reapproval requires a fresh fit and balance review without posting a result');
 await c('#accept');await next();await c('#run');
 a=await last();check(a.spec.rows.length===613&&a.spec.rows[0]===3,'same rows used throughout');
 const rare=structuredClone(sheet);rare.columns[4].values[1]='rare';await fresh(rare);await fit('weight');
 check(await found('#notice',/one group/),'no overlap category handled');
 const custom=structuredClone(sheet);custom.example=false;custom.columns[2].name='Age <img src=x onerror=alert(1)>';custom.columns[9].values=rows.map(r=>+r[9]>0?'yes':'no');
 await p.setViewportSize({width:775,height:525});await inject(custom);
 check(await blank(),'own workbook no guesses');await pic('small-variables');
 await pick({vars:['CL','CN'],id:''});await sel('#treated','1');await sel('#scale','binary');
 check(!await q('#event').inputValue(),'binary event requires a choice');await sel('#event','yes');
 await c('#detect');await next();await design('weight');await next();await c('#allLinear');await next();await pic('small');
 check(await q('main img').count()===0,'escaped heading');
 check(await p.evaluate(()=>document.body.scrollWidth<=innerWidth&&document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth+2),'narrow window fits');
 await review();await c('#run');a=await last();
 check(a.spec.binary&&a.spec.event==='yes'&&a.html.includes('Risk difference')&&!a.html.includes('<img'),'binary risk difference with hostile heading');
 await inject({type:'reported'});await to(0);
 await c('[data-role="exposure"]');await column('CO');
 check(await bound('exposure')==='CO'&&await q('[data-column="CK"]').isEnabled(),'replace treatment without having to clear it first');
 await next();
 check(!await q('#treated').inputValue()&&await q('#event').inputValue()==='yes','recoding required for changed treatment only');
 check(await q('nav [data-step="4"]').isDisabled()&&await q('nav [data-step="5"]').isDisabled(),'remapping removes access to previous balance and outcome');
 await sel('#treated','1');await next();
 check(!await q('#confirmStudy').isChecked(),'changed treatment requires reviewing study assumptions again');
 await to(0);await c('[data-role="outcome"]');await column('CQ');await next();
 check(!await q('#scale').inputValue()&&!await q('#event').count()&&await q('#treated').inputValue()==='1','replacing the outcome resets its type and event');

 // StatsDirect's mark for missing data: an asterisk is a missing value in any role, as an empty cell is.
 const star=structuredClone(sheet);star.example=false;
 star.columns[9].values[0]='*';star.columns[2].values[1]='*';star.columns[4].values[2]=' * ';star.columns[1].values[3]='*';
 await fresh(star);await pick();
 check(await q('#treated option:not([value=""])').count()===2&&!(await read('#treated')).includes('*'),'an asterisk is not offered as a treatment code');
 await sel('#treated','1');await sel('#scale','continuous');await c('#detect');
 check(await q('#typeCL').inputValue()==='continuous'&&await q('#typeCN').inputValue()==='factor','a numeric column with an asterisk stays numeric, and an asterisk is no category');
 await next();await design('weight');await guard(2,'rows with an asterisk are exclusions that need confirmation');
 check(await found('main',/610/)&&await found('main',/asterisk/)&&!await q('#exclusions').isChecked(),'four rows with an asterisk are counted as missing');
 await c('#exclusions');await next();await c('#allLinear');
 check(!(await read('main')).includes('*')||!/=\s*\*/.test(await read('main')),'no asterisk level among the model terms');
 await next();await review();await c('#run');
 const starred=await last();
 check(starred.type==='report'&&starred.spec.rows.length===610&&starred.spec.rows[0]===6&&starred.html.includes('asterisk')&&
   starred.spec.vars.every(v=>!(v.levels||[]).includes('*')),'the analysis and its record use the 610 complete rows only');
 await inject({type:'reported'});

 // File > Print: the step alone, with the workbook and sheet named above it.
 await p.emulateMedia({media:'print'});
 check(await q('main').isVisible()&&await q('#source').isVisible()&&!await q('nav').isVisible()&&!await q('footer').isVisible()&&!await q('.local').isVisible(),
   'the print layout shows the step under the workbook and sheet names, without the step bar or the buttons');
 check(await p.evaluate(()=>getComputedStyle(document.querySelector('main')).overflowY==='visible'&&getComputedStyle(document.body).display==='block'),
   'the whole step prints, not only the part in view');
 await p.emulateMedia({media:'screen'});
 check(await q('nav').isVisible()&&await q('footer').isVisible(),'the screen layout returns after printing');
 await inject({type:'stale',message:'Worksheet changed. Reload before printing.'});
 await p.emulateMedia({media:'print'});
 check(!await q('main').isVisible()&&!await q('#source').isVisible()&&await q('#notice').isVisible()&&
   await found('#notice',/Reload before printing/),'stale print layout omits the invalid analysis and retains its warning');
 await p.emulateMedia({media:'screen'});
 await c('#reload');await inject(sheet);
 await p.emulateMedia({media:'print'});
 check(await q('main').isVisible()&&await q('#source').isVisible()&&!await q('#notice').isVisible(),
   'the print layout recovers after a fresh worksheet load');
}).catch(e=>{console.error(e);process.exitCode=1})
