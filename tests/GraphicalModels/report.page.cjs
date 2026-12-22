// Add to report and the editor as a pane, in a real browser with a mock host in place of StatsDirect:
// what the page sends for a report item, what it shows while the item is on its way and afterwards,
// and the layout at the widths a docked pane can have.
// Needs a Playwright package and the installed Microsoft Edge:
//   STATSDIRECT_PLAYWRIGHT_PATH=<folder of playwright-core> node report.page.cjs
if(!process.env.STATSDIRECT_PLAYWRIGHT_PATH){console.log('SKIP Graphical models page checks (report): STATSDIRECT_PLAYWRIGHT_PATH names no Playwright package');process.exit(0)}
const {chromium}=require(process.env.STATSDIRECT_PLAYWRIGHT_PATH);
const {readFileSync}=require("node:fs");
const {join}=require("node:path");
const assert=require("node:assert/strict");
const dir=join(__dirname,'../../StatsDirectUI/GraphicalModels');
const linked=readFileSync(join(__dirname,'fixtures/exchange/linked-example.json'),'utf8');
const get=n=>readFileSync(join(dir,n),'utf8');
const host=`<script>
const sent=[];
const ctx={type:'context',workbook:'Coaching study.xlsx',bookId:'book',revision:'one',canEmbed:true,library:{active:'',models:[]},sheets:['Study'],sheet:'Study',row:1,first:'A',last:'E'};
const headers=['Prior score','Coaching','Practice','Exam score','Survey reply'];
let receive;
const reply=msg=>receive({data:msg});
window.chrome.webview={
 addEventListener:(k,f)=>{receive=f},
 postMessage:m=>{
  sent.push(m);
  if(m.type==='ready'||m.type==='refresh')reply(ctx);
  if(m.type==='headers')reply({...ctx,...m,headers:headers.map((v,i)=>({column:String.fromCharCode(65+i),heading:v})),skipped:0});
 }
};
</script>`;
const html=get('editor.html').replace('<!--STYLE-->',()=>'<style>'+get('editor.css')+'</style>').replace('<!--GRAPH-->',()=>'<script>'+get('graph.js')+'</script>').replace('<!--EDITOR-->',()=>host+'<script>'+get('editor.js')+'</script>');
(async()=>{
const b=await chromium.launch({channel:'msedge',headless:true,args:['--no-first-run','--disable-background-networking']});
try{
 const page=await b.newPage({viewport:{width:1330,height:820},offline:true});
 const errors=[];
 page.on('pageerror',err=>errors.push(err.message));
 page.setDefaultTimeout(3500);
 const q=s=>page.locator(s);
 const click=async s=>{
   if(s==='#yes')await page.evaluate(()=>{window.dialogClosed=new Promise((resolve,reject)=>{
     const timer=setTimeout(()=>reject(new Error('Confirmation dialog did not close')),2500);
     document.querySelector('#confirm').addEventListener('close',()=>{clearTimeout(timer);resolve(true)},{once:true});
   })});
   await q(s).click();
   if(s==='#yes')await page.evaluate(()=>window.dialogClosed);
 };
 const text=async(s,pat)=>assert.match(await q(s).textContent(),pat);
 const disabled=async ids=>Promise.all(ids.map(id=>q('#'+id).isDisabled()));
 const last=()=>page.evaluate(()=>sent.findLast(m=>m.type==='report'));
 // One item sent and acknowledged, as StatsDirect acknowledges it.
 const add=async()=>{
   await click('#report');
   const item=await last();
   await page.evaluate(()=>reply({type:'reported',name:'Report 1'}));
   await text('#activity',/^Added to Report 1\.$/);
   return item;
 };
 await page.setContent(html);

 // The button and the guide.
 assert.equal(await q('#report').textContent(),'Add to report');
 assert.equal(await page.evaluate(()=>document.querySelector('#report').nextElementSibling.id),'embed');
 assert.equal(await q('#report').isDisabled(),true,'an empty diagram has nothing to add');
 const guide=(await q('#help').textContent()).replace(/\s+/g,' ');
 assert.match(guide,/reopens with its linked columns in StatsDirect for Windows\. StatsDirect for Mac does not show diagrams yet\./);
 assert.doesNotMatch(guide,/on Windows and Mac/);
 assert.match(guide,/Add to report\. Add to report puts the picture, the minimal adjustment sets, your Adjust for check and the variables with their worksheet columns into the report that receives results\./);
 assert.match(guide,/The pane\. Drag the pane's left edge to resize it\. Pop out opens it as a separate window and Dock returns it\. Close keeps your diagram until StatsDirect closes\. Help opens the full Help page\./);
 console.log('PASS the button stands before Save in workbook, waits for a diagram, and the guide describes Add to report, the pane and where a saved diagram reopens');

 // The linked example before its links are confirmed: the item says which links are still to review.
 await page.evaluate(data=>reply({type:'opened',data,name:'linked-example.json'}),linked);
 await text('#stats',/0 linked.*5 links to review/);
 assert.equal(await q('#report').isDisabled(),false);
 await click('#report');
 let item=await last();
 assert.equal(item.variables.length,5);
 assert.ok(item.variables.every(v=>v.review===true&&/^Study![A-E]1$/.test(v.column)&&v.workbook==='Coaching study.xlsx'));
 assert.ok(item.notes.includes('Column links to review: Prior score, Coaching, Practice, Exam score, Survey reply.'));
 // While the item is on its way, the actions that would cross it wait, and a second click sends nothing.
 assert.deepEqual(await disabled(['report','embed','blank','example','open','save']),[true,true,true,true,true,true]);
 await text('#activity',/^Adding the diagram to a report…$/);
 assert.equal(await page.evaluate(()=>{document.querySelector('#report').click();return sent.filter(m=>m.type==='report').length}),1);
 await page.evaluate(()=>reply({type:'reported',name:'Report 1'}));
 await text('#activity',/^Added to Report 1\.$/);
 assert.equal(await page.evaluate(()=>document.querySelector('#activity').dataset.tone),'');
 assert.deepEqual(await disabled(['report','embed','blank','example','open','save']),[false,false,false,false,false,false]);
 console.log('PASS one item at a time: the buttons wait while an item is on its way, and the page says where it went');

 // The example with its links confirmed: every part of the item.
 await click('#read');await text('#review',/5 matching links/);
 await click('#review button');await click('#yes');
 await text('#stats',/5 variables.*6 arrows.*5 linked/);
 item=await add();
 assert.deepEqual(Object.keys(item).sort(),['exposure','notes','outcome','own','sets','svg','title','type','unmeasured','variables']);
 assert.equal(item.title,'Coaching and exam scores');
 assert.equal(item.exposure,'Coaching');assert.equal(item.outcome,'Exam score');
 assert.deepEqual(item.sets,[['Prior score']]);
 assert.deepEqual(item.own,{names:['Prior score'],title:'Sufficient under this DAG',why:'Blocks Coaching ← Prior score → Exam score.'});
 assert.deepEqual(item.unmeasured,[]);
 assert.deepEqual(item.notes,['Under the arrows and measurement assumptions shown.']);
 const row=(name,role,letter)=>({name,role,column:'Study!'+letter+'1',heading:name,workbook:'Coaching study.xlsx',review:false});
 assert.deepEqual(item.variables,[row('Prior score','Adjusted','A'),row('Coaching','Exposure','B'),row('Practice','Measured','C'),row('Exam score','Outcome','D'),row('Survey reply','Measured','E')]);
 // The tab and the item say the same.
 assert.equal(await q('#assessment').textContent(),item.own.title+item.own.why);
 await text('#sets',/Prior score/);
 assert.equal(await q('#qualifier').textContent(),item.notes[0]);

 // The picture: the drawing alone, its corner at 0 0, a margin all round, nothing of the page's own styling, no worksheet names.
 const pic=await page.evaluate(svg=>{
   const parsed=new DOMParser().parseFromString(svg,'image/svg+xml'),root=parsed.documentElement;
   if(parsed.querySelector('parsererror'))return {error:'not XML'};
   const holder=document.createElement('div');holder.style.cssText='position:absolute;visibility:hidden';holder.innerHTML=svg;document.body.append(holder);
   const group=holder.querySelector('svg>g'),box=group.getBBox(),m=group.transform.baseVal.consolidate().matrix;
   const result={box:root.getAttribute('viewBox'),width:root.getAttribute('width'),height:root.getAttribute('height'),
     left:box.x+m.e,top:box.y+m.f,right:box.x+m.e+box.width,bottom:box.y+m.f+box.height,
     children:[...root.children].map(c=>c.localName).join(' '),paper:['x','y','width','height','fill'].map(k=>root.querySelector('rect').getAttribute(k)).join(' '),
     attributes:[...root.attributes].map(a=>a.name).sort().join(' '),
     tags:[...new Set([...root.querySelectorAll('*')].map(e=>e.localName))].sort().join(' '),
     texts:[...root.querySelectorAll('text')].map(t=>t.textContent),ends:[...root.querySelectorAll('[marker-end]')].every(p=>root.querySelector('#'+p.getAttribute('marker-end').slice(5,-1))),
     left_over:document.querySelectorAll('body>svg').length};
   holder.remove();
   return result;
 },item.svg);
 assert.match(pic.box,/^0 0 \d+ \d+$/);
 const [,,w,h]=pic.box.split(' ').map(Number);
 assert.equal(pic.width,String(w));assert.equal(pic.height,String(h));
 assert.equal(pic.attributes,'height viewBox width xmlns');
 assert.equal(pic.children,'title rect defs g');
 assert.equal(pic.paper,`0 0 ${w} ${h} white`);
 assert.equal(pic.tags,'defs g marker path rect text title');
 assert.ok(pic.left>=20&&pic.top>=20&&pic.right<=w-20&&pic.bottom<=h-20,'the drawing sits inside its box with a margin: '+JSON.stringify(pic));
 assert.ok(pic.ends,'each arrow finds its arrowhead in the picture');
 assert.ok(['Prior score','Coaching','Practice','Exam score','Survey reply','Exposure','Outcome','Adjusted','Measured','Baseline'].every(t=>pic.texts.includes(t)),pic.texts.join('|'));
 assert.ok(!item.svg.includes('Coaching study.xlsx')&&!item.svg.includes('Study!')&&!/\sstyle=/.test(item.svg));
 assert.equal(pic.left_over,0,'the picture measured in the page is taken out again');
 console.log('PASS the item carries the diagram, the sets and the finding that the Total effect tab shows, the variables with their columns, and a picture of the drawing alone');

 // No adjustment set of its own; a set that blocks a causal path; an unmeasured variable; no exposure.
 await click('#choices input[value=A]');
 item=await add();
 assert.equal(item.own,null);
 assert.equal(item.variables[0].role,'Measured');
 await click('#choices input[value=C]');
 item=await add();
 assert.deepEqual(item.own.names,['Practice']);
 assert.equal(item.own.title,'Blocks a causal path');
 assert.equal(await q('#assessment').textContent(),item.own.title+item.own.why);
 assert.equal(item.variables[2].role,'Adjusted');
 await click('#choices input[value=C]');
 await q('#name').fill('Motivation');await q('#unmeasured').check();await click('#add');
 await text('#stats',/6 variables/);
 item=await add();
 assert.deepEqual(item.unmeasured,['Motivation']);
 assert.deepEqual(item.variables[5],{name:'Motivation',role:'Unmeasured',column:'',heading:'',workbook:'',review:false});
 await q('#x').selectOption('');
 item=await add();
 assert.equal(item.exposure,'');assert.equal(item.outcome,'');
 assert.deepEqual(item.sets,[]);assert.equal(item.own,null);
 assert.equal(item.notes[0],'Adjustment was not checked: the diagram needs two different measured variables as exposure and outcome.');
 assert.ok(item.variables.every(v=>v.role!=='Exposure'));
 await q('#x').selectOption('B');
 // An arrow against the time order: the item says that adjustment was not checked, and why.
 await click('#showNode');await q('#nodePick').selectOption('A');await q('#time').fill('12');await q('#time').press('Tab');await click('#showEffect');
 await text('#sets',/time order/);
 item=await add();
 assert.equal(item.exposure,'Coaching');assert.equal(item.outcome,'Exam score');
 assert.deepEqual(item.sets,[]);assert.equal(item.own,null);
 assert.match(item.notes[0],/^Adjustment was not checked: an arrow runs from Prior score to (Coaching|Exam score), but Prior score is later in the time order\.$/);
 await click('#showNode');await q('#nodePick').selectOption('A');await q('#time').fill('1');await q('#time').press('Tab');await click('#showEffect');
 await text('#sets',/Prior score/);
 console.log('PASS the item follows the diagram: no set of its own, a set that blocks a causal path, an unmeasured variable, no exposure, an arrow against the time order');

 // A refusal is said plainly and leaves the button ready. Neither it nor a notice from the pane disturbs a save that is on its way.
 await click('#report');
 await page.evaluate(()=>reply({type:'reportFailed',message:'This report is full.'}));
 await text('#activity',/^This report is full\.$/);
 assert.equal(await page.evaluate(()=>document.querySelector('#activity').dataset.tone),'error');
 assert.equal(await q('#report').isDisabled(),false);
 await click('#embed');
 await text('#subtitle',/Saving workbook/);
 assert.deepEqual(await disabled(['report','embed']),[true,true]);
 await page.evaluate(()=>reply({type:'notice',message:'Could not move the window: busy'}));
 await text('#activity',/^Could not move the window: busy$/);
 await page.evaluate(()=>reply({type:'reportFailed',message:'Finish what is in progress, then add the diagram to the report.'}));
 await text('#subtitle',/Saving workbook/);
 assert.deepEqual(await disabled(['report','embed']),[true,true]);
 await page.evaluate(()=>reply({type:'error',message:'The workbook could not be saved.'}));
 await text('#subtitle',/Unsaved changes/);
 assert.deepEqual(await disabled(['report','embed']),[false,false]);
 // Coming back to the editor asks StatsDirect to look at the worksheet again.
 assert.deepEqual(await page.evaluate(()=>{sent.length=0;window.dispatchEvent(new Event('focus'));return sent.map(m=>m.type)}),['focus']);
 console.log('PASS a refusal is plain and leaves the button ready, a save on its way is not disturbed, and focus is reported');

 // The layout at the sizes of a pane: three columns down to 821 wide, and below that the diagram above the two panels.
 const layout=()=>page.evaluate(()=>{
   const r=s=>{const b=document.querySelector(s).getBoundingClientRect();return {x:Math.round(b.x),y:Math.round(b.y),w:Math.round(b.width),h:Math.round(b.height)}};
   const top=document.querySelector('main').getBoundingClientRect().top;
   return {left:r('#left'),middle:r('#middle'),right:r('#right'),stage:r('#stage'),composer:r('.composer'),main:r('main'),width:innerWidth,height:innerHeight,
     overflow:Array.from(document.querySelectorAll('main,body,header,#left,#right,#middle,.bar,.composer')).filter(v=>v.scrollWidth>v.clientWidth+1).map(v=>v.id||v.className||v.tagName),
     buttons:[...document.querySelectorAll('header button')].filter(b=>{const c=b.getBoundingClientRect();return !(c.left>=0&&c.right<=innerWidth&&c.width>20&&c.bottom<=top+1)}).map(b=>b.id)};
 });
 for(const [width,height] of [[1229,1250],[960,950],[850,545],[821,600]]){
   await page.setViewportSize({width,height});await click('#fit');
   const l=await layout();
   assert.deepEqual(l.overflow,[],width+' wide');assert.deepEqual(l.buttons,[],width+' wide');
   assert.ok(l.left.x<l.middle.x&&l.middle.x<l.right.x&&l.left.y===l.middle.y&&l.middle.y===l.right.y&&l.middle.w>=380,'three columns at '+width+': '+JSON.stringify(l));
 }
 for(const [width,height] of [[820,690],[768,690],[683,590],[520,700],[420,600],[420,460]]){
   await page.setViewportSize({width,height});await click('#fit');
   const l=await layout();
   assert.deepEqual(l.overflow,[],width+' wide');assert.deepEqual(l.buttons,[],width+' wide');
   assert.ok(l.middle.x===0&&l.middle.w===width&&l.left.y===l.right.y&&l.left.y>=l.middle.y+l.middle.h-1&&l.left.x===0&&l.right.x>=l.left.w-1&&Math.abs(l.left.w+l.right.w-width)<=1,
     'the diagram above the two panels at '+width+'x'+height+': '+JSON.stringify(l));
   assert.ok(l.stage.h>=100&&l.composer.y+l.composer.h<=l.left.y+1&&(height<500||(l.left.h>=120&&l.right.h>=120)),'room for the diagram, the arrow row and the panels at '+width+'x'+height+': '+JSON.stringify(l));
 }
 assert.deepEqual(errors,[]);
 console.log('PASS three columns at 821 wide and more, and below that the diagram above the worksheet and effect panels, with every header button in view, down to 420 wide');
}finally{await b.close()}
})().catch(e=>{console.error(e.stack?.slice(0,1500));process.exitCode=1});
