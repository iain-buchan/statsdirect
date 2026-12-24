// Add to report and the editor in its tab, in a real browser with a mock host in place of StatsDirect:
// what the page sends for a report item, what it shows while the item is on its way and afterwards,
// what the main window's File menu and the toolbar's Help ask of the page, and the layout at the widths
// a tab can have, from a wide window down to a narrow one.
// Needs a Playwright package and the installed Microsoft Edge:
//   STATSDIRECT_PLAYWRIGHT_PATH=<folder of playwright-core> node report.page.cjs
if(!process.env.STATSDIRECT_PLAYWRIGHT_PATH){console.log('SKIP Graphical Model Designer page checks (report): STATSDIRECT_PLAYWRIGHT_PATH names no Playwright package');process.exit(0)}
const {chromium}=require(process.env.STATSDIRECT_PLAYWRIGHT_PATH);
const {readFileSync}=require("node:fs");
const {join}=require("node:path");
const assert=require("node:assert/strict");
const dir=join(__dirname,'../../StatsDirectUI/GraphicalModels');
const linked=readFileSync(join(__dirname,'fixtures/exchange/linked-example.json'),'utf8');
const get=n=>readFileSync(join(dir,n),'utf8');
const host=`<script>
const sent=[];
const ctx={type:'context',workbook:'Coaching study.xlsx',bookId:'book',revision:'one',library:{active:'',models:[]},sheets:['Study'],sheet:'Study',row:1,first:'A',last:'E'};
const headers=['Prior score','Coaching','Practice','Exam score','Survey reply'];
let receive;
const reply=msg=>receive({data:msg});
window.chrome.webview={
 addEventListener:(k,f)=>{receive=f},
 postMessage:m=>{
  sent.push(m);
  if(m.type==='ready'||m.type==='refresh')reply(ctx);
  // Whether the columns of the links are there: as the headings say or, for the checks below, as window.away says of a workbook that is not open.
  if(m.type==='check')Promise.resolve().then(()=>reply({type:'checked',id:m.id,links:m.links.map(l=>window.away?{state:'closed'}:
   headers[l.column.charCodeAt(0)-65]===l.heading?{state:'same',workbook:ctx.workbook,sheet:l.sheet,column:l.column}:{state:'changed'})}));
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
   await text('#activity',/^Added to Report 1\. Double-click the diagram there to edit it\.$/);
   return item;
 };
 await page.setContent(html);

 // The button and the guide.
 assert.equal(await q('#report').textContent(),'Add to report');
 assert.equal(await page.evaluate(()=>{const b=document.querySelector('#report');return b.classList.contains('primary')&&!b.nextElementSibling&&!document.querySelector('#embed')}),true,'Add to report is the main button, and the last');
 assert.equal(await q('#report').isDisabled(),true,'an empty diagram has nothing to add');
 assert.equal(await page.evaluate(()=>[...document.querySelectorAll('header .tools button')].map(b=>b.textContent).join(' | ')),'How to | Help | New | Example | Open diagram | Save diagram | Export SVG | Add to report');
 const guide=(await q('#help').textContent()).replace(/\s+/g,' ');
 assert.match(guide,/Start your own\. Choose New\. Select the columns you want in the worksheet, then choose Graphics → Graphical Model Designer, or Refresh here: the headings in row 1 of those columns are listed under Column headings\. A selection within one row lists those cells\./);
 assert.match(guide,/Diagrams in a workbook\. StatsDirect 5\.4\.14 to 5\.4\.16 could save diagrams inside an Excel workbook\. Such a workbook still opens its diagram and lists its diagrams under Workbook\. Changes to one are not written to the workbook: choose Save diagram to keep it as a file\./);
 assert.match(guide,/Save diagram\. Click the title to name your diagram\. Save diagram \(Ctrl\+S\) keeps the editable diagram, with its heading details, as a file of its own: it asks for a name the first time and then saves to the same file\./);
 assert.match(guide,/Add to report\. Add to report puts the picture, the minimal adjustment sets, your Adjust for check and the variables with their worksheet columns into the report that receives results\./);
 assert.match(guide,/The report comes to the front to show what was added: click the Graphical Model Designer tab to return to the diagram\. To change it later, double-click the diagram in the report, or right-click it and choose Edit diagram: it opens here again, and Add to report adds the changed diagram as a new item\. Use Save diagram to keep the diagram as a file of its own too\./);
 assert.match(guide,/The tab\. The Graphical Model Designer opens as a tab beside your workbooks and reports, with the full width of the window\. File → Save and Save As do what Save diagram does, and File → Open opens a diagram file\. Closing the tab ends the editor: you are asked first if the diagram has changes that are not saved\./);
 assert.doesNotMatch(guide,/\bpane\b|Pop out|\bDock\b|Save in workbook|JSON|on Windows and Mac/);
 console.log('PASS Add to report is the main button and waits for a diagram, and the guide describes the selected columns, diagram files, Add to report, the tab and the diagrams of older workbooks');

 // The linked example with its columns in place: the item says where they are, and nothing else about them.
 await page.evaluate(data=>reply({type:'opened',data,name:'linked-example.json'}),linked);
 await text('#stats',/5 linked$/);
 assert.equal(await q('#report').isDisabled(),false);
 await click('#report');
 let item=await last();
 assert.equal(item.variables.length,5);
 assert.ok(item.variables.every(v=>v.review===false&&/^Study![A-E]1$/.test(v.column)&&v.workbook==='Coaching study.xlsx'));
 assert.ok(!item.notes.some(note=>/column/i.test(note)),item.notes.join(' '));
 // While the item is on its way, the actions that would cross it wait, and a second click sends nothing.
 assert.deepEqual(await disabled(['report','blank','example','open','save']),[true,true,true,true,true]);
 await text('#activity',/^Adding the diagram to a report…$/);
 assert.equal(await page.evaluate(()=>{document.querySelector('#report').click();return sent.filter(m=>m.type==='report').length}),1);
 await page.evaluate(()=>reply({type:'reported',name:'Report 1'}));
 await text('#activity',/^Added to Report 1\. Double-click the diagram there to edit it\.$/);
 assert.equal(await page.evaluate(()=>document.querySelector('#activity').dataset.tone),'');
 assert.deepEqual(await disabled(['report','blank','example','open','save']),[false,false,false,false,false]);
 console.log('PASS one item at a time: the buttons wait while an item is on its way, and the page says where it went');

 // A column that the worksheet no longer has, and a workbook that is not open: the item says so in words.
 const change=(heading,away)=>page.evaluate(([heading,away])=>{headers[2]=heading;window.away=away;reply({type:'stale'});reply({...ctx,revision:heading+away})},[heading,away]);
 await change('Homework',false);await text('#stats',/4 linked.*1 column not found$/);
 item=await add();
 assert.deepEqual(item.variables.map(v=>v.review),[false,false,true,false,false]);
 assert.ok(item.notes.includes('Linked columns not found in the worksheet: Practice.'));
 await change('Practice',true);await text('#stats',/5 linked$/);
 item=await add();
 assert.ok(item.variables.every(v=>v.review===false));
 assert.ok(item.notes.includes('The linked columns were not compared with Coaching study.xlsx, which was not open.'));
 await change('Practice',false);await text('#stats',/5 linked$/);

 // The example, every part of the item.
 await text('#stats',/5 variables.*6 arrows.*5 linked$/);
 item=await add();
 assert.deepEqual(Object.keys(item).sort(),['diagram','exposure','notes','outcome','own','sets','svg','title','type','unmeasured','variables']);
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

 // The diagram goes with its picture, as a diagram file holds it, so that the report can give it back.
 await click('#save');
 const saved=await page.evaluate(()=>sent.findLast(m=>m.type==='save').data);
 assert.deepEqual(JSON.parse(item.diagram),JSON.parse(saved));
 assert.ok(!item.diagram.includes('\n')&&item.diagram.includes('Coaching study.xlsx'));
 await page.evaluate(()=>reply({type:'saved',kind:'save',name:'Coaching.json',file:'t1'}));
 // A double-click on it in the report. The diagram on screen is the same one: it stays, with its file and its checked links.
 const offer=data=>page.evaluate(data=>reply({type:'opened',data,name:'Report 1',file:'',offered:true,report:true}),data);
 await offer(item.diagram);
 await text('#activity',/^This is the diagram in Report 1\.$/);
 await text('#subtitle',/^Saved · Coaching\.json$/);await text('#stats',/5 linked/);
 // An edited diagram on screen is not lost to the one in the report without a question.
 await q('#title').fill('Edited since');await q('#title').press('Tab');
 await offer(item.diagram);
 await text('#ask',/^Discard unsaved changes\?$/);
 await click('#confirm button[value=cancel]');
 assert.equal(await q('#title').inputValue(),'Edited since');
 await offer(item.diagram);await click('#yes');
 await text('#activity',/^Opened the diagram in Report 1\. Add to report adds the changed diagram as a new item\.$/);
 assert.equal(await q('#title').inputValue(),'Coaching and exam scores');
 assert.equal(await q('#subtitle').textContent(),'Not saved as a file','a diagram from a report has no file of its own');
 await text('#stats',/5 linked$/);assert.equal(await q('#reviewArea').isVisible(),false);assert.doesNotMatch(await q('#map').textContent(),/\?/);
 await click('#save');
 assert.equal(await page.evaluate(()=>sent.findLast(m=>m.type==='save').file),'','so Save asks for a name');
 await page.evaluate(()=>reply({type:'cancelled',kind:'save'}));
 await offer('{"format":"Another"}');
 assert.equal(await page.evaluate(()=>document.querySelector('#activity').dataset.tone),'error','what is not a diagram is refused, and the diagram on screen stays');
 assert.equal(await q('#title').inputValue(),'Coaching and exam scores');
 console.log('PASS the diagram goes into the report with its picture and opens from there again: the same diagram stays as it is, an edited one is asked about, and it has no file of its own');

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

 // A refusal is said plainly and leaves the button ready, and so does a notice from StatsDirect.
 await click('#report');
 await page.evaluate(()=>reply({type:'reportFailed',message:'This report is full.'}));
 await text('#activity',/^This report is full\.$/);
 assert.equal(await page.evaluate(()=>document.querySelector('#activity').dataset.tone),'error');
 assert.equal(await q('#report').isDisabled(),false);
 await page.evaluate(()=>reply({type:'notice',message:'Could not move the window: busy'}));
 await text('#activity',/^Could not move the window: busy$/);
 assert.equal(await q('#report').isDisabled(),false);
 // Coming back to the editor asks StatsDirect to look at the worksheet again.
 assert.deepEqual(await page.evaluate(()=>{sent.length=0;window.dispatchEvent(new Event('focus'));return sent.map(m=>m.type)}),['focus']);
 console.log('PASS a refusal is plain and leaves the button ready, and focus is reported');

 // Help in the page's own toolbar, and what File, Save and Save As of the main window ask of the page.
 assert.equal(await page.evaluate(()=>{const b=document.querySelector('#helpPage');return b.previousElementSibling.id+' | '+b.textContent+' | '+b.nextElementSibling.textContent}),'guide | Help | New');
 const types=run=>page.evaluate(run);
 assert.deepEqual(await types(()=>{sent.length=0;document.querySelector('#helpPage').click();return sent.map(m=>m.type)}),['help']);
 assert.deepEqual(await types(()=>{const guide=document.querySelector('#help');guide.showModal();sent.length=0;reply({type:'command',name:'save'});reply({type:'command',name:'saveAs'});guide.close();return sent.map(m=>m.type)}),[],'nothing is saved behind the open guide');
 assert.deepEqual(await types(()=>{sent.length=0;reply({type:'command',name:'save'});return sent.map(m=>[m.type,m.file,m.as])}),[['save','',false]],'Save asks StatsDirect to save the diagram, which has no file yet');
 await page.evaluate(()=>reply({type:'saved',kind:'save',name:'Copy.json',file:'c'.repeat(32)}));
 await text('#activity',/^Saved Copy\.json\.$/);await text('#subtitle',/^Saved · Copy\.json$/);
 assert.deepEqual(await types(()=>{sent.length=0;reply({type:'command',name:'save'});reply({type:'command',name:'saveAs'});return sent.map(m=>[m.type,m.file,m.as])}),
   [['save','c'.repeat(32),false],['save','c'.repeat(32),true]],'then Save names that file, and Save As asks for another name');
 assert.deepEqual(await types(()=>{sent.length=0;reply({type:'command',name:'print'});return sent.map(m=>m.type)}),[],'a command the page does not know does nothing');
 console.log('PASS Help in the toolbar asks StatsDirect for the Help page; Save and Save As from the main window save the diagram as a file, and neither works behind the open guide');

 // The layout at the sizes a tab can have: three columns down to 821 wide, where the diagram has all the width that the two
 // side columns leave, and below that the diagram above the two panels.
 const layout=()=>page.evaluate(()=>{
   const r=s=>{const b=document.querySelector(s).getBoundingClientRect();return {x:Math.round(b.x),y:Math.round(b.y),w:Math.round(b.width),h:Math.round(b.height)}};
   const top=document.querySelector('main').getBoundingClientRect().top;
   return {left:r('#left'),middle:r('#middle'),right:r('#right'),stage:r('#stage'),composer:r('.composer'),main:r('main'),width:innerWidth,height:innerHeight,
     overflow:Array.from(document.querySelectorAll('main,body,header,#left,#right,#middle,.bar,.composer')).filter(v=>v.scrollWidth>v.clientWidth+1).map(v=>v.id||v.className||v.tagName),
     buttons:[...document.querySelectorAll('header button')].filter(b=>{const c=b.getBoundingClientRect();return !(c.left>=0&&c.right<=innerWidth&&c.width>20&&c.bottom<=top+1)}).map(b=>b.id)};
 });
 for(const [width,height] of [[2400,1300],[1920,1000],[1500,950],[1229,1250],[960,950],[850,545],[821,600]]){
   await page.setViewportSize({width,height});await click('#fit');
   const l=await layout();
   assert.deepEqual(l.overflow,[],width+' wide');assert.deepEqual(l.buttons,[],width+' wide');
   assert.ok(l.left.x<l.middle.x&&l.middle.x<l.right.x&&l.left.y===l.middle.y&&l.middle.y===l.right.y&&l.middle.w>=380,'three columns at '+width+': '+JSON.stringify(l));
   // In a wide window the side columns keep their greatest widths, 270 and 332, and the diagram has the rest.
   if(width>=1500)assert.ok(l.left.w<=271&&l.right.w<=333&&l.middle.w>=width-604&&l.stage.w>=width-604,'the diagram has the width of a wide tab at '+width+': '+JSON.stringify(l));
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
 console.log('PASS three columns at 821 wide and more, with the diagram taking the width of a wide tab up to 2400, and below that the diagram above the worksheet and effect panels, with every header button in view, down to 420 wide');

 // File, Print: the paper shows the diagram alone under its name, without the toolbar, the side panels or the arrow row.
 await page.setViewportSize({width:1000,height:1300});await click('#fit');
 await page.emulateMedia({media:'print'});
 const printed=await page.evaluate(()=>{
   const seen=s=>{const e=document.querySelector(s),b=e.getBoundingClientRect();return getComputedStyle(e).display!=='none'&&b.width>1&&b.height>1};
   const map=document.querySelector('#map').getBoundingClientRect();
   return {left:['header .tools','#subtitle','#left','#right','.bar','.composer','#activity','footer','#welcome'].filter(seen),missing:['#title','#stage','#map'].filter(s=>!seen(s)),
     width:Math.round(map.width),height:Math.round(map.height),words:document.querySelector('#map').textContent.includes('Exam score')};
 });
 assert.deepEqual([printed.left,printed.missing],[[],[]],JSON.stringify(printed));
 assert.ok(printed.width>=900&&printed.height>=700&&printed.words,'the drawing has the paper: '+JSON.stringify(printed));
 if(process.env.STATSDIRECT_GM_SHOTS)await page.screenshot({path:join(process.env.STATSDIRECT_GM_SHOTS,'report-print.png')});
 await page.emulateMedia({media:null});
 assert.deepEqual(errors,[]);
 console.log('PASS in print the page shows the diagram alone under its name');
}finally{await b.close()}
})().catch(e=>{console.error(e.stack?.slice(0,1500));process.exitCode=1});
