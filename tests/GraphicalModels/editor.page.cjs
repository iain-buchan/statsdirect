// The Graphical Model Designer editor page in a real browser, with a mock host in place of StatsDirect.
// Needs a Playwright package and the installed Microsoft Edge:
//   STATSDIRECT_PLAYWRIGHT_PATH=<folder of playwright-core> node editor.page.cjs
// Without the variable the checks are skipped, as in Learning/authored-build.test.mjs.
if(!process.env.STATSDIRECT_PLAYWRIGHT_PATH){console.log('SKIP Graphical Model Designer page checks (editor): STATSDIRECT_PLAYWRIGHT_PATH names no Playwright package');process.exit(0)}
const {chromium}=require(process.env.STATSDIRECT_PLAYWRIGHT_PATH);
const {readFileSync,writeFileSync}=require("node:fs");
const {join}=require("node:path");
const assert=require("node:assert/strict");
const dir=join(__dirname,'../../StatsDirectUI/GraphicalModels');
const linked=readFileSync(join(__dirname,'fixtures/exchange/linked-example.json'),'utf8');
const get=n=>readFileSync(join(dir,n),'utf8');
const host=`<script>
const calls=[];
const ctx={type:'context',workbook:'Coaching study.xlsx',bookId:'book',revision:'one',sheets:['Study'],sheet:'Study',row:1,first:'A',last:'E'};
let headers=['Prior score','Coaching','Practice','Exam score','Survey reply'];
let savedText='',picture='',dirtyNow=false;
let receive;
const reply=msg=>receive({data:msg});
// Where the workbook in front has the column of a link, as StatsDirect finds it: in its place, or as the one other column with its heading.
const nfc=s=>s.normalize('NFC');
const find=l=>{
 const row=headers.map((v,i)=>({column:String.fromCharCode(65+i),same:nfc(v)===nfc(l.heading)}));
 if(ctx.sheets.some(s=>nfc(s)===nfc(l.sheet))&&row.some(c=>c.column===l.column&&(c.same||!l.row)))return l.column;
 const others=l.row&&l.heading.trim()?row.filter(c=>c.same):[];
 return others.length===1?others[0].column:'';
};
const checked=m=>({type:'checked',id:m.id,links:m.links.map(l=>{
 const open=nfc(l.workbook)===nfc(ctx.workbook),column=find(l);
 return column?{state:open?'same':'here',workbook:ctx.workbook,sheet:ctx.sheet,column}:{state:open?'changed':'closed'};
})});
const asked=[];
window.chrome.webview={
 addEventListener:(k,f)=>{receive=f},
 postMessage:m=>{
  calls.push(m.type);
  if(m.type==='dirty')dirtyNow=m.value;
  if(m.type==='ready'||m.type==='refresh'&&!window.delayRefresh)reply(ctx);
  if(m.type==='check'){asked.push(m);if(!window.silent)Promise.resolve().then(()=>reply(checked(m)))}   // the answer comes after the page has finished what it was doing
  if(m.type==='headers')reply({...ctx,...m,headers:headers.map((v,i)=>({column:String.fromCharCode(65+i),heading:v})),skipped:0});
  if(m.type==='save'){savedText=m.data;window.lastSave=m;reply({type:'saved',kind:'save',name:'test.json',file:'f'.repeat(32)})}
  if(m.type==='open')reply({type:'opened',data:savedText,name:'test.json'});
  if(m.type==='svg'){picture=m.data;reply({type:'saved',kind:'svg',name:'test.svg'})}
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
   await q(s).click(s === '#addall' ? {timeout: 15000} : {});
   if(s==='#yes')await page.evaluate(()=>window.dialogClosed);
 };
 const state=()=>page.evaluate(()=>JSON.parse(savedText));
 const text=async(s,pat)=>assert.match(await q(s).textContent(),pat);
 const shot=async file=>process.env.STATSDIRECT_GM_SHOTS?page.screenshot({path:join(process.env.STATSDIRECT_GM_SHOTS,file+'.png')}):null;
 const pick=async(a,v)=>q(a).selectOption(v);
 await page.setContent(html);
 // The linked example, opened from a file: its five columns are compared with the open workbook at once. There is nothing to confirm.
 await page.evaluate(data=>reply({type:'opened',data,name:'linked-example.json'}),linked);
 await text('#stats',/5 linked$/);await text('#activity',/^Opened linked-example\.json\.$/);
 assert.equal(await q('#reviewArea').isVisible(),false);
 assert.deepEqual(await page.evaluate(()=>[calls.includes('headers'),asked.length,asked[0].links.length,Object.keys(asked[0].links[0])]),[false,1,5,['workbook','sheet','row','column','heading']]);
 await text('[data-node=A]',/A · Adjusted/);await text('[data-node=B]',/B · Exposure/);
 assert.doesNotMatch(await q('#map').textContent(),/\?/,'no mark beside a column that is in its place');
 await click('#read');
 await shot('start');
 assert.deepEqual(errors,[]);
 await text('#stats',/5 variables.*6 arrows.*5 linked/);
 await text('#assessment',/Blocks Coaching ← Prior score → Exam score/);
 await click('#edge');await text('#activity',/Exam score → Coaching → Practice → Exam score/);
 await text('#stats',/6 arrows/);
 await shot('cycle');
 for (const [width,height] of [[1080,680],[850,545],[1420,840]]){
   await page.setViewportSize({width,height});
   await click('#fit');
   await shot('resized'+width);
   const overflow=await page.evaluate(()=>Array.from(document.querySelectorAll('main,body,#left,#right,#middle,.bar,.composer')).filter(v=>v.scrollWidth>v.clientWidth+1).map(v=>v.id||v.className||v.tagName));
   assert.deepEqual(overflow,[]);
 }
 await click('#choices input[value=C]');await text('#assessment',/Blocks a causal path/);
 await click('#choices input[value=C]');await click('#choices input[value=E]');await text('#assessment',/collider/);
 await click('#sets button');await text('#assessment',/Sufficient/);
 await click('[data-node=A]');await pick('#role','u');await click('#yes');await click('#showEffect');
 await text('#sets',/No sufficient set/);assert.equal(await q('#choices input[value=A]').isDisabled(),true);
 await click('#undo');await text('#stats',/5 linked/);await text('#sets',/Prior score/);
 await click('#redo');await text('#sets',/No sufficient set/);
 await click('#undo');
 const move=await q('[data-node=E]').boundingBox();
 await page.mouse.move(move.x+33,move.y+22);await page.mouse.down();await page.mouse.move(move.x+128,move.y-12,{steps:5});await page.mouse.up();
 assert.ok(Math.abs((await q('[data-node=E]').boundingBox()).x-move.x)>40);
 await click('#undo');
 await click('#connect');await click('[data-node=B]');await click('[data-node=D]');await text('#stats',/7 arrows/);
 await click('#edge');await text('#stats',/6 arrows/);
 const baseNode=await q('[data-node=B] .outline').boundingBox();
 const endNode=await q('[data-node=D] .outline').boundingBox();
 await page.mouse.move(baseNode.x+baseNode.width-1,baseNode.y+baseNode.height/2);
 await page.mouse.down();
 await page.mouse.move(endNode.x+22,endNode.y+endNode.height/2,{steps:12});
 await page.mouse.up();
 await text('#stats',/7 arrows/);await click('#undo');await text('#stats',/6 arrows/);
 await click('#guide');assert.equal(await q('#help').isVisible(),true);await page.keyboard.press('Escape');
 await pick('#from','A');await pick('#to','A');await click('#edge');await text('#activity',/itself/);
 await click('#groups');await text('#assessment',/Sufficient/);
 await click('#tidy');await click('#save');await click('#export');
 const data=await state();
 assert.equal(data.nodes[0].link.heading,'Prior score');
 assert.equal(data.edges.length,6);
 assert.equal(data.groups,false);
 assert.equal(await page.evaluate(()=>dirtyNow),false);
 assert.ok(await page.evaluate(()=>picture.includes('<svg')&&picture.includes('Exam score')&&!picture.includes('Coaching study.xlsx')&&!new DOMParser().parseFromString(picture,'image/svg+xml').querySelector('parsererror')));
 await click('#blank');await text('#stats',/0 variables/);
 await click('#open');await text('#stats',/5 linked$/);await click('#read');
 await page.evaluate(()=>{reply({type:'stale'});headers[0]='Earlier score';reply({...ctx,revision:'two'})});
 // One heading is another one now: that column alone is named, in words, and the others need nothing.
 await text('#stats',/4 linked.*1 column not found$/);await text('[data-node=A]',/A not found · Adjusted/);
 await text('#review',/^The linked column of Prior score \(Study!A1\) was not found\. To link again, choose Read headings and drag the right heading onto the variable\.The adjustment sets do not depend on the links\.$/);
 await text('#activity',/^1 linked column was not found\. See Workbook links\.$/);
 assert.doesNotMatch(await q('#map').textContent(),/\?/);assert.equal(await q('#review button').count(),0);
 await shot('not-found');
 await click('#read');
 await click('[data-node=A]');assert.equal(await q('#link').isDisabled(),true);await text('#bound',/This column was not found\. Choose Read headings, then link the variable to the right heading\./);
 await pick('#column','0');await click('#link');await text('#explain',/Prior score.*→.*Earlier score/);
 await click('#yes');await text('#stats',/5 linked$/);assert.equal(await q('#reviewArea').isVisible(),false);
 await q('#label').fill('Prior score (renamed)');await q('#label').press('Tab');
 await click('#save');assert.equal((await state()).nodes[0].link.heading,'Earlier score');
 await click('#blank');await click('#tray button:first-child');await text('#stats',/1 variables/);
 await click('#addall');await text('#stats',/5 linked/);
 await pick('#x','v2');await pick('#y','v4');await text('#sets',/No adjustment needed/);
 await q('#name').fill('Other factor');await q('#unmeasured').check();await click('#add');
 await click('[data-node=v6]');await pick('#role','other');
 await q('#group').fill('New group');await q('#group').press('Tab');await click('#pin');
 await click('#delete');await click('#yes');await text('#stats',/5 variables/);
 await click('#undo');await text('#stats',/6 variables/);
 await click('#blank');await click('#yes');
 await q('#name').fill('Questionnaire');await click('#add');
 await q('#tray button:first-child').dragTo(q('[data-node=v1]'));await click('#yes');
 await text('#stats',/1 linked/);
 await q('#tray button:nth-child(2)').dragTo(q('#map'),{targetPosition:{x:100,y:100}});
 await text('#stats',/2 linked/);
 await click('#save');await click('#blank');
 await page.evaluate(()=>{headers=['Baseline','Baseline','', 'Coaching & support','练习'];reply({...ctx,revision:'three'})});await click('#read');await click('#addall');
 await click('#save');let duplicate=await state();
 assert.deepEqual(duplicate.nodes.map(n=>n.label),['Baseline','Baseline','Column C','Coaching & support','练习']);
 await text('#from',/Study!A1.*Study!B1/);
 await page.evaluate(()=>{const copy=JSON.parse(savedText);copy.edges=[['v1','v2'],['v2','v1']];reply({type:'opened',data:JSON.stringify(copy)})});
 await text('#activity',/cycle/);await text('#stats',/5 variables.*0 arrows/);
 await click('#example');await click('#showNode');await pick('#nodePick','A');await q('#time').fill('12');await q('#time').press('Tab');await click('#showEffect');await text('#sets',/time order/);
 await click('#undo');await text('#assessment',/Sufficient/);
 await click('#export');assert.deepEqual(errors,[]);
 await click('#save');await click('#blank');
 const book='École.xlsx',sheet='Étude',heading='Résultat',long='L'.repeat(159)+'🔬'+'z'.repeat(351);
 async function source(book,sheet,headings,revision){
   await page.evaluate(([workbook,sheet,headings,revision])=>{
     headers=headings;Object.assign(ctx,{workbook,sheet,sheets:[sheet],last:String.fromCharCode(64+headers.length),revision});reply({...ctx});
   },[book,sheet,headings,revision]);await click('#read');
 }
 await source(book,sheet,[heading,long,'','Other'],'port1');
 await click('#addall');await click('#save');
 const original=await state();
 assert.equal(original.nodes[1].label,'L'.repeat(159));assert.equal(original.nodes[1].link.heading,long);
 await click('#open');await text('#stats',/4 linked$/);
 // The other Unicode form of the names and headings says the same, and the file keeps its spelling.
 await source(book.normalize('NFD'),sheet.normalize('NFD'),[heading.normalize('NFD'),long,'','Other'],'port2');
 await text('#stats',/4 linked$/);assert.equal(await page.evaluate(()=>dirtyNow),false);
 await click('#save');assert.deepEqual(await state(),original);
 // A heading that is gone: the user links the variable to another column, and is asked first. The question lapses when the worksheet changes.
 await source(book,sheet,['Wrong column',long,'','Other','Result'],'port3');
 await text('#stats',/3 linked.*1 column not found$/);await click('#showNode');await pick('#nodePick','v1');
 assert.equal(await q('#column').inputValue(),'');assert.equal(await q('#link').isDisabled(),true);
 await pick('#column','4');await click('#link');
 await text('#explain',/A1.*→.*E1/);
 await page.evaluate(()=>{reply({type:'stale'})});await click('#yes');await text('#activity',/Read headings again/);
 await click('#save');assert.deepEqual(await state(),original);
 // The heading is there twice, and not where it was: StatsDirect does not guess.
 await source(book,sheet,['Wrong column',long,'','Other',heading,heading],'port4');
 await text('#stats',/3 linked.*1 column not found$/);
 assert.equal(await q('#column').inputValue(),'');assert.equal(await q('#link').isDisabled(),true);
 // It is there once: the link follows its column by itself, in what Undo and Redo hold too, and the diagram still counts as unchanged.
 await q('#time').fill('3');await q('#time').press('Tab');await click('#save');
 await source(book,sheet,['Wrong column',long,'','Other',heading],'port5');
 await text('#stats',/4 linked$/);await text('[data-node=v1]',/E · Measured/);assert.equal(await page.evaluate(()=>dirtyNow),false);
 await click('#undo');assert.equal(await q('#time').inputValue(),'');await text('#stats',/4 linked$/);await click('#save');
 const moved=structuredClone(original);moved.nodes[0].link.column='E';
 assert.deepEqual(await state(),moved);await click('#redo');assert.equal(await q('#time').inputValue(),'3');await click('#undo');
 await page.evaluate(()=>{reply({type:'stale'});headers.unshift('New');ctx.last='F';ctx.revision='port5b';reply({...ctx})});
 await text('#activity',/^1 linked column was not found\. See Workbook links\.$/);await text('[data-node=v1]',/F · Measured/);
 await text('#review',/^The linked column of Column C \(Étude!C1\) was not found\./);   // a column without a heading cannot be found again
 await page.evaluate(()=>{reply({type:'stale'});headers.shift();ctx.last='E';ctx.revision='port5c';reply({...ctx})});
 await text('#stats',/4 linked$/);await click('#save');assert.deepEqual(await state(),moved);await click('#open');await text('#stats',/4 linked$/);
 // Two linked columns are deleted, one after the other, and each time the next one moves into the place. The diagram stays one that can be saved
 // and opened, the deleted columns are named as they were, and their links are back with the columns.
 const columns=['One','Two','Three','Four'],unlinked=[];
 await click('#blank');await source('Data.xlsx','Sheet1',columns,'del0');await click('#addall');await click('#save');const whole=await state();
 for(const [n,gone] of [['Two','Two (Sheet1!B1)'],['Three','Two (Sheet1!B1), Three (Sheet1!B1)']]){
   unlinked.push(n);await source('Data.xlsx','Sheet1',columns.filter(c=>!unlinked.includes(c)),'del'+n);
   await text('#stats',new RegExp((4-unlinked.length)+' linked.*'+unlinked.length+' column'));
   assert.ok((await q('#review').textContent()).includes(gone+(unlinked.length>1?'. To link':' was not found.')),await q('#review').textContent());
   assert.equal(await page.evaluate(()=>dirtyNow),false);
 }
 await text('[data-node=v4]',/B · Measured/);await click('#showNode');await pick('#nodePick','v2');
 await text('#bound',/^Data\.xlsx · Sheet1!B1\nTwo\nThis column was not found\./);
 await click('#save');const deleted=await state();
 assert.deepEqual(deleted.nodes.map(n=>[n.link.workbook,n.link.column,n.link.heading]),[['Data.xlsx','A','One'],['Missing column · Data.xlsx','B','Two'],['Missing column · v3 · Data.xlsx','B','Three'],['Data.xlsx','B','Four']]);
 await click('#open');await text('#stats',/2 linked.*2 columns not found$/);
 await source('Data.xlsx','Sheet1',columns,'del9');await text('#stats',/4 linked$/);await click('#save');assert.deepEqual(await state(),whole);
 for(const [to,said] of [[['One','Two','New','Three','Four'],/^2 linked columns have moved in the worksheet\. Their links follow them\.$/],[['One','Two','Three','New','Four'],/^1 linked column has moved in the worksheet\. Its link follows it\.$/]]){
   await page.evaluate(to=>{reply({type:'stale'});headers=to;ctx.revision+='+';reply({...ctx})},to);
   await text('#activity',said);await text('#stats',/4 linked$/);assert.equal(await page.evaluate(()=>dirtyNow),false);
 }
 await source(book,sheet,['Wrong column',long,'','Other',heading],'port5d');
 await page.evaluate(copy=>reply({type:'opened',data:JSON.stringify(copy)}),moved);await text('#stats',/4 linked$/);await click('#save');assert.deepEqual(await state(),moved);
 for(const edit of [{column:'XFE'},{row:0},{workbook:'dir/work.xlsx'},{column:'B',heading:'different'},{heading:'\uD801'},{row:1048577}]){
   let bad=structuredClone(moved);Object.assign(bad.nodes[0].link,edit);
   await page.evaluate(copy=>reply({type:'opened',data:JSON.stringify(copy)}),bad);
   await text('#activity',/Invalid or unsupported/);await click('#save');assert.deepEqual(await state(),moved);
 }
 const movedHeadings=['Wrong column',long,'','Other',heading];
 // A renamed worksheet: the columns with a heading are found again. The one without is not.
 await source(book,'Another sheet',movedHeadings,'port6');
 await text('#stats',/3 linked.*1 column not found$/);await click('#showNode');await pick('#nodePick','v1');await text('#bound',/Another sheet!E1/);
 await source(book,sheet,movedHeadings,'port6b');await text('#stats',/4 linked$/);await click('#save');assert.deepEqual(await state(),moved);
 // The linked workbook is not open, and the one in front has the same columns: that is said, and one choice links to it. Undo takes it back.
 await source('Renamed.xlsx',sheet,movedHeadings,'port7');
 await text('#stats',/4 linked$/);await text('[data-node=v1]',/E · Measured/);
 await text('#review',/^The linked columns are in École\.xlsx, which is not open\. Renamed\.xlsx has the same columns\.Link to Renamed\.xlsxThe adjustment sets do not depend on the links\.$/);
 assert.equal(await page.evaluate(()=>dirtyNow),false);
 await click('#showEffect');await shot('not-open');
 await click('#review button');await text('#activity',/^Linked to Renamed\.xlsx\.$/);assert.equal(await q('#reviewArea').isVisible(),false);
 await click('#save');const elsewhere=structuredClone(moved);for(const n of elsewhere.nodes)n.link.workbook='Renamed.xlsx';
 assert.deepEqual(await state(),elsewhere);
 await click('#undo');await text('#review',/^The linked columns are in École\.xlsx, which is not open\./);
 await click('#showNode');await pick('#nodePick','v1');
 assert.equal(await q('#column').inputValue(),'4');
 await click('#link');await text('#explain',/École.xlsx.*→.*Renamed.xlsx/);await click('#yes');
 await click('#save');const mixed=structuredClone(moved);mixed.nodes[0].link.workbook='Renamed.xlsx';
 assert.deepEqual(await state(),mixed);await click('#open');await text('#review',/^The linked columns are in École\.xlsx, which is not open\. Renamed\.xlsx has the same columns\./);
 await source(book,sheet,movedHeadings,'port8');await text('#review',/^The linked columns are in Renamed\.xlsx, which is not open\. École\.xlsx has the same columns\./);
 await click('#save');assert.deepEqual(await state(),mixed);
 // Some of its columns only, then none: the diagram works as before, and nothing is offered.
 await source('Third.xlsx',sheet,['Wrong column',long,'','Changed'],'port8b');
 await text('#review',/^The linked columns are in Renamed\.xlsx, École\.xlsx, which are not open\. Third\.xlsx has 2 of these 4 columns\.Link to Third\.xlsx/);
 await source('Third.xlsx','Sheet9',['x','y'],'port8c');
 await text('#review',/^The linked columns are in Renamed\.xlsx, École\.xlsx, which are not open\.The adjustment sets do not depend on the links\.$/);
 await text('#stats',/4 linked$/);assert.equal(await q('#review button').count(),0);
 await click('#blank');await source(book,sheet,['',''],'port9');
 await q('#row').fill('0');await q('#row').press('Tab');await click('#read');
 await click('#addall');await click('#save');const letters=await state();
 assert.deepEqual(letters.nodes.map(n=>[n.link.column,n.link.row,n.link.heading,n.time]),[['A',0,'',null],['B',0,'',null]]);
 await click('#open');await text('#stats',/2 linked$/);assert.equal(await q('#reviewArea').isVisible(),false);
 await click('#save');assert.deepEqual(await state(),letters);
 await click('#open');await text('#stats',/2 linked$/);await click('#read');assert.equal(await q('#tray button').count(),2);
 await page.evaluate(()=>{window.delayRefresh=true;window.beforeRefresh=calls.filter(x=>x==='headers').length;});
 await click('#refresh');
 assert.equal(await q('#read').isDisabled(),true,'read held while the workbook list refreshes');
 assert.equal(await q('#tray button').count(),0);
 await page.evaluate(()=>{document.getElementById('read').click();reply({...ctx,row:0})});
 assert.equal(await page.evaluate(()=>calls.filter(x=>x==='headers').length===beforeRefresh),true);
 await click('#read');assert.equal(await q('#tray button').count(),2);
 await q('#row').fill('1');await q('#row').press('Tab');
 assert.equal(await q('#tray button').count(),0,'the list of another row is removed when the range changes');
 await click('#refresh');await page.evaluate(()=>reply({type:'error',message:'Workbook unavailable'}));
 assert.equal(await q('#refresh').isDisabled(),false);await page.evaluate(()=>{window.delayRefresh=false;});
 await click('#refresh');await click('#read');await text('#stats',/2 linked$/);
 await page.evaluate(()=>{window.delayRefresh=true});await click('#refresh');
 await click('#showNode');await q('#label').fill('Local draft during refresh');await q('#label').press('Tab');
 await page.evaluate(()=>reply({...ctx,bookId:'different',revision:'port10'}));
 assert.equal(await page.evaluate(()=>dirtyNow),true);
 await click('#save');const after=await state();letters.nodes[0].label='Local draft during refresh';
 assert.deepEqual(after,letters);
 const pending=await b.newPage({viewport:{width:1330,height:820},offline:true});
 pending.on('pageerror',err=>errors.push(err.message));
 pending.setDefaultTimeout(3500);
 await pending.setContent(html.replace("if(m.type==='headers')reply(","if(m.type==='headers')window.finishRead=()=>reply("));
 await pending.locator('#read').click();
 assert.equal(await pending.evaluate(()=>typeof window.finishRead),'function');
 await pending.locator('#name').fill('Local edit during a heading read');await pending.locator('#add').click();
 await pending.evaluate(()=>window.finishRead());
 assert.equal(await pending.evaluate(()=>dirtyNow),true);
 await pending.locator('#save').click();
 const draft=await pending.evaluate(()=>JSON.parse(savedText));
 assert.equal(draft.nodes.length,1);assert.equal(draft.nodes[0].label,'Local edit during a heading read');assert.equal(draft.nodes[0].link,null);
 await pending.close();
 // The answers about the links: none, one for an earlier question, and one for a workbook that could not be read.
 const link=await b.newPage({viewport:{width:1330,height:820},offline:true});
 link.on('pageerror',err=>errors.push(err.message));
 link.setDefaultTimeout(3500);
 await link.setContent(html);
 const seen=async()=>link.evaluate(()=>[document.getElementById('stats').textContent.replace(/^.*arrows {2}· {2}/,''),!document.getElementById('reviewArea').hidden,document.getElementById('map').textContent.includes('?')]);
 await link.evaluate(data=>{window.silent=true;reply({type:'opened',data,name:'the report',report:true})},linked);
 assert.deepEqual(await seen(),['5 linked',false,false],'nothing is said while nothing is known');
 assert.match(await link.locator('#activity').textContent(),/^Opened the diagram in the report\. Add to report adds the changed diagram as a new item\.$/);
 await link.evaluate(()=>{const first=asked[0],gone=first.links.map(()=>({state:'changed'}));reply({type:'stale'});reply({...ctx,revision:'later'});reply({type:'checked',id:first.id,links:gone})});
 assert.deepEqual(await seen(),['5 linked',false,false],'an answer about an earlier state of the worksheet is ignored');
 assert.equal(await link.evaluate(()=>asked.length),2);
 await link.evaluate(()=>reply({type:'checked',id:asked[1].id,links:asked[1].links.map(()=>({state:'unknown'}))}));
 assert.deepEqual(await seen(),['5 linked',false,false],'a workbook that cannot be read now is not reported as changed');
 await link.evaluate(()=>{window.silent=false;headers[4]='Another';reply({type:'stale'});reply({...ctx,revision:'last'})});
 assert.deepEqual(await seen(),['4 linked  ·  1 column not found',true,false],'it is asked again after the next change');
 // The diagram arrives before anything is known of the workbooks, as it does when a double-click in a report opens the designer.
 await link.goto('about:blank');await link.setContent(html.replace("if(m.type==='ready'||","if(m.type==='ready'&&!window.early||").replace('const calls=[];','window.early=true;const calls=[];'));
 await link.evaluate(data=>reply({type:'opened',data,name:'the report',report:true}),linked);
 assert.equal(await link.evaluate(()=>asked.length),0);
 await link.evaluate(()=>reply(ctx));
 assert.deepEqual(await seen(),['5 linked',false,false]);assert.equal(await link.evaluate(()=>asked.length),1);
 await link.evaluate(()=>reply({type:'context',workbook:'',bookId:'',revision:'',sheets:[],sheet:'',row:1,first:'A',last:'A'}));
 await link.close();
 console.log('PASS the links are compared unasked, whichever comes first, the diagram or the workbook; late and unreadable answers say nothing');
 // The columns that are selected in the worksheet, as StatsDirect lists them unasked when the Graphics command is chosen.
 const sel=await b.newPage({viewport:{width:1330,height:820},offline:true});
 sel.on('pageerror',err=>errors.push(err.message));
 sel.setDefaultTimeout(3500);
 await sel.setContent(html);
 const listing=extra=>sel.evaluate(extra=>reply({type:'headers',preloaded:true,workbook:ctx.workbook,bookId:ctx.bookId,revision:ctx.revision,sheet:'Study',row:1,first:'A',last:'A',headers:[],skipped:0,...extra}),extra);
 await listing({row:3,headers:[{column:'B',heading:'Coaching'},{column:'D',heading:'Exam score'}],skipped:1,limited:true});
 assert.equal(await sel.locator('#tray button').count(),2);
 assert.equal(await sel.locator('#row').inputValue(),'3');
 assert.match(await sel.locator('#scope').textContent(),/^2 columns from your worksheet selection · 1 skipped · first 256 only · Only row 3$/);
 assert.match(await sel.locator('#activity').textContent(),/^The columns you selected are listed under Column headings\./);
 assert.equal(await sel.evaluate(()=>calls.includes('headers')),false,'the page asked for nothing');
 await sel.locator('#tray button').first().click();
 assert.match(await sel.locator('#stats').textContent(),/1 variables.*1 linked/);
 await sel.locator('#save').click();
 assert.deepEqual(await sel.evaluate(()=>{const l=JSON.parse(savedText).nodes[0].link;return [l.sheet,l.row,l.column,l.heading]}),['Study',3,'B','Coaching']);
 await listing({revision:'earlier',headers:[{column:'A',heading:'Late'}]});
 assert.equal(await sel.locator('#tray button').count(),2,'a listing for an earlier state of the workbook is ignored');
 await listing({headers:[{column:'C',heading:'Practice'}]});
 assert.match(await sel.locator('#scope').textContent(),/^1 column from your worksheet selection · Only row 1$/);
 await listing({skipped:2});
 assert.match(await sel.locator('#activity').textContent(),/^No usable headings in the columns you selected\./);
 assert.match(await sel.locator('#scope').textContent(),/^0 columns from your worksheet selection · 2 skipped · Only row 1$/);
 await sel.close();
 console.log('PASS the columns selected in the worksheet are listed unasked, with the row that was read, and a listing for an earlier state of the workbook is ignored');
 // A workbook of StatsDirect 5.4.14 to 5.4.16 that holds two diagrams, with synthetic host answers only. The page shows them
 // and never writes them: a changed diagram is saved as a file of its own.
 const first='a'.repeat(32),second='b'.repeat(32);
 const savedDoc={...data,title:'Study diagram',groups:true};
 const alternate=structuredClone(savedDoc);alternate.title='Alternative';alternate.nodes[2].label='Practice – Mac';
 const ids=savedDoc.nodes.map(n=>n.id);
 const seed={library:{active:second,models:[
   {id:first,diagram:savedDoc,verified:ids},{id:second,diagram:alternate,verified:ids}
 ]}};
 await page.goto('about:blank');
 await page.setContent(html.replace('let headers=[',()=> 'Object.assign(ctx,'+JSON.stringify(seed)+');let headers=['));
 await text('#stats',/5 linked/);assert.equal(await q('#modelPick').inputValue(),second);
 assert.equal(await page.evaluate(()=>calls.includes('headers')),false);
 assert.equal(await q('#title').inputValue(),'Alternative');
 await text('#subtitle',/^From the workbook · Coaching study\.xlsx$/);
 await text('#modelList',/^Diagrams in this workbook/);await text('#modelNote',/Changes are not written to the workbook/);
 assert.equal(await q('#embed').count(),0);
 await text('#assessment',/Sufficient/);await text('[data-node=C]',/Practice – Mac/);
 for(const [width,height] of [[850,545],[1080,680],[1450,885]]){
    await page.setViewportSize({width,height});
    const overflow=await page.evaluate(()=>Array.from(document.querySelectorAll('header,main,body,#left,#right,#middle,.bar,.composer')).filter(v=>v.scrollWidth>v.clientWidth+1).map(v=>v.id||v.className||v.tagName));
    assert.deepEqual(overflow,[]);
 }
 await shot('workbook-diagram');
 assert.equal(await q('#savedLinks button').count(),5);
 await click('#savedLinks button:nth-child(3)');await text('#bound',/Study!C1/);
 assert.equal(await page.evaluate(()=>calls.includes('headers')),false);
 await click('#showEffect');
 await pick('#modelPick',first);await text('#stats',/5 linked/);
 assert.equal(await q('#title').inputValue(),'Study diagram');
 const title=async s=>{await q('#title').fill(s);await q('#title').press('Tab')};
 await title('Draft');await pick('#modelPick',second);await text('#ask',/Discard unsaved changes/);
 assert.deepEqual(await page.evaluate(()=>[...document.querySelectorAll('#confirm button')].map(b=>b.textContent)),['Cancel','Discard']);
 await page.keyboard.press('Escape');
 assert.equal(await q('#modelPick').inputValue(),first);
 assert.equal(await q('#title').inputValue(),'Draft');
 // Save: the first time with no file, afterwards with the token that StatsDirect gave for the file. Save As asks for another name.
 await page.keyboard.press('Control+s');
 assert.equal((await state()).title,'Draft');
 assert.deepEqual(await page.evaluate(()=>[lastSave.file,lastSave.as]),['',false]);
 assert.equal(await page.evaluate(()=>dirtyNow),false);
 await text('#subtitle',/^Saved · test\.json$/);await text('#activity',/^Saved test\.json\.$/);
 assert.equal(await q('#modelPick').inputValue(),first,'a diagram saved as a file is still the one that the workbook lists');
 await title('Newer edit');await page.keyboard.press('Control+Shift+S');
 assert.deepEqual(await page.evaluate(()=>[JSON.parse(lastSave.data).title,lastSave.file,lastSave.as]),['Newer edit','f'.repeat(32),true]);
 await title('From the menu');await page.evaluate(()=>reply({type:'command',name:'save'}));
 assert.deepEqual(await page.evaluate(()=>[JSON.parse(lastSave.data).title,lastSave.file,lastSave.as]),['From the menu','f'.repeat(32),false]);
 await page.evaluate(()=>reply({type:'command',name:'saveAs'}));
 assert.equal(await page.evaluate(()=>lastSave.as),true);
 // The links follow their columns, with the user's unsaved edit and the history kept.
 await title('Unsaved edit');
 const moveColumns=revision=>page.evaluate(revision=>{
    ctx.revision=revision;ctx.workbook='Renamed.xlsx';ctx.sheet='Revised';ctx.sheets=['Revised'];headers.unshift('New '+revision);
    for(const m of ctx.library.models)for(const n of m.diagram.nodes){
      const l=n.link;l.sheet=ctx.sheet;l.workbook=ctx.workbook;l.column=String.fromCharCode(l.column.charCodeAt(0)+1);
    }
    reply({type:'stale'});reply({...ctx});
 },revision);
 await moveColumns('three');
 await text('#stats',/5 linked/);await text('#activity',/^Workbook links checked\.$/);
 assert.equal(await q('#title').inputValue(),'Unsaved edit');assert.equal(await page.evaluate(()=>dirtyNow),true);
 await text('#subtitle',/^Unsaved changes · test\.json$/);
 await click('#save');
 const updated=await state();assert.equal(updated.nodes[2].link.column,'D');assert.equal(updated.nodes[2].link.workbook,'Renamed.xlsx');assert.equal(updated.title,'Unsaved edit');
 assert.equal(await page.evaluate(()=>dirtyNow),false);
 await click('#undo');assert.equal(await q('#title').inputValue(),'From the menu');
 await text('#stats',/5 linked/);assert.equal(await page.evaluate(()=>dirtyNow),true);
 await click('#redo');assert.equal(await page.evaluate(()=>dirtyNow),false);
 // A diagram of the workbook that has not been changed follows its columns too, and still counts as unchanged.
 await pick('#modelPick',second);await text('#stats',/5 linked/);await text('#subtitle',/^From the workbook · Renamed\.xlsx$/);
 await moveColumns('four');
 await text('#stats',/5 linked/);assert.equal(await page.evaluate(()=>dirtyNow),false);
 await text('#subtitle',/^From the workbook · Renamed\.xlsx$/);
 await click('#savedLinks button:nth-child(3)');await text('#bound',/Revised!E1/);await click('#showEffect');
 // A deleted column is reported as not found: nothing takes its place by itself.
 await page.evaluate(()=>{
   const m=ctx.library.models[1];m.diagram.nodes[2].link.workbook='Missing column · Renamed.xlsx';m.verified=m.verified.filter(id=>id!=='C');
   headers[headers.indexOf('Practice')]='Another';ctx.revision='five';reply({type:'stale'});reply({...ctx});
 });
 await text('#stats',/4 linked.*1 column not found$/);await text('#review',/^The linked column of Practice – Mac \(Revised!E1\) was not found\./);
 await click('#read');assert.equal(await q('#review button').count(),0);
 // A diagram with unsaved changes stays when another workbook comes to the front, and so do its links.
 await title('Draft before workbook change');
 await page.evaluate(()=>{window.silent=true;reply({...ctx,bookId:'other'})});
 assert.equal(await q('#title').inputValue(),'Draft before workbook change');
 await text('#activity',/^Kept the diagram from Renamed\.xlsx\.$/);
 await page.evaluate(()=>{window.silent=false;reply(checked(asked.at(-1)))});
 await text('#stats',/4 linked.*1 column not found$/);
 assert.equal(await q('#modelPick').inputValue(),'');
 await page.evaluate(()=>{ctx.revision='six';reply({...ctx})});
 await text('#stats',/4 linked/);assert.equal(await q('#title').inputValue(),'Draft before workbook change');
 assert.equal(await q('#modelPick').inputValue(),second);
 await pick('#modelPick',first);await click('#yes');
 assert.equal(await q('#modelPick').inputValue(),first);assert.equal(await page.evaluate(()=>dirtyNow),false);
 // A prior cancellation and the next model selection can share an event-loop turn.
 const toggles=await page.evaluate(([a,b])=>{
   const q=id=>document.getElementById(id),results=[];
   for(let i=0;i<10;i++){
     q('title').value='Temporary '+i;q('title').dispatchEvent(new Event('change'));
     q('blank').click();q('confirm').close('cancel');
     q('modelPick').value=i%2?a:b;q('modelPick').dispatchEvent(new Event('change'));
     q('yes').click();results.push(q('modelPick').value);
   }
   return results;
 },[first,second]);
 assert.deepEqual(toggles,Array.from({length:10},(_,i)=>i%2?first:second));
 // An unchanged diagram of one workbook gives way to the diagram of the workbook that comes to the front. A diagram with a file
 // of its own stays, and so does a new diagram that the user has begun.
 await page.evaluate(()=>reply({...ctx,bookId:'other'}));assert.equal(await q('#modelPick').inputValue(),second);
 await click('#save');await text('#subtitle',/^Saved · test\.json$/);
 await page.evaluate(()=>reply({...ctx,bookId:'third'}));
 assert.equal(await q('#modelPick').inputValue(),'');assert.equal(await q('#title').inputValue(),'Alternative');
 await text('#subtitle',/^Saved · test\.json$/);
 assert.equal(await page.evaluate(()=>calls.some(c=>['activate','update','embed'].includes(c))),false,'nothing is ever asked of the workbook but its headings');
 await page.evaluate(()=>reply({...ctx,bookId:'none',library:{active:'',models:[]}}));
 assert.equal(await q('#modelList').isVisible(),false);assert.equal(await q('#modelNote').isVisible(),false);
 console.log('PASS a workbook\'s diagrams are shown with their links, chosen from the list and never written; a changed one is saved as a file; links follow moved columns with edits and history kept');
 console.log('PASS in-progress diagram edits preserved across delayed workbook refresh and a late heading response');
 console.log('PASS no stale heading request or list of headings during a delayed refresh, range change or refresh error');
 assert.deepEqual(errors,[]);
 console.log('PASS Unicode names and 512-unit headings, preserved file spelling, headings that are gone or there twice, moved columns followed with nothing to save, a lapsed question, rejected invalid addresses and unchanged model');
 console.log('PASS a workbook that is not open is named and one choice links to the workbook in front, a renamed worksheet is followed, mixed-workbook links kept separately, letters-only row zero round trip');
 console.log('PASS editing, linking, grouping, time order, adjustment and cycle feedback, undo/redo, SVG, model round trip, 4 viewport sizes');
}finally{await b.close()}
})().catch(e=>{console.error(e.stack?.slice(0,1100));process.exitCode=1});
