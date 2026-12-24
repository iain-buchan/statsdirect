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
window.chrome.webview={
 addEventListener:(k,f)=>{receive=f},
 postMessage:m=>{
  calls.push(m.type);
  if(m.type==='dirty')dirtyNow=m.value;
  if(m.type==='ready'||m.type==='refresh'&&!window.delayRefresh)reply(ctx);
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
   await q(s).click();
   if(s==='#yes')await page.evaluate(()=>window.dialogClosed);
 };
 const state=()=>page.evaluate(()=>JSON.parse(savedText));
 const text=async(s,pat)=>assert.match(await q(s).textContent(),pat);
 const shot=async file=>process.env.STATSDIRECT_GM_SHOTS?page.screenshot({path:join(process.env.STATSDIRECT_GM_SHOTS,file+'.png')}):null;
 const pick=async(a,v)=>q(a).selectOption(v);
 await page.setContent(html);
 // The linked example: opened from a file, its five links confirmed against the headings that the user reads.
 await page.evaluate(data=>reply({type:'opened',data,name:'linked-example.json'}),linked);
 await text('#stats',/0 linked.*5 links to review/);
 await click('#read');await text('#review',/5 matching links/);
 await click('#review button');await click('#yes');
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
 await click('#open');await text('#stats',/5 links to review/);
 await click('#review button');await click('#yes');await text('#stats',/5 linked/);
 await page.evaluate(()=>{reply({type:'stale'});headers[0]='Earlier score';reply({...ctx,revision:'two'})});
 await click('#read');await text('#stats',/5 links to review/);
 await click('#review button');await click('#yes');await text('#stats',/4 linked.*1 links to review/);
 await click('[data-node=A]');assert.equal(await q('#link').isDisabled(),true);
 await pick('#column','0');await click('#link');await text('#explain',/Prior score.*→.*Earlier score/);
 await click('#yes');await text('#stats',/5 linked/);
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
 await click('#open');await text('#stats',/0 linked.*4 links to review/);
 await source(book.normalize('NFD'),sheet.normalize('NFD'),[heading.normalize('NFD'),long,'','Other'],'port2');
 await text('#review',/4 matching/);await click('#review button');await click('#yes');
 await text('#stats',/4 linked/);await click('#save');assert.deepEqual(await state(),original);
 await source(book,sheet,['Wrong column',long,'','Other',heading],'port3');
 await text('#review',/3 matching/);await click('#showNode');await pick('#nodePick','v1');
 assert.equal(await q('#column').inputValue(),'4');await click('#link');
 await text('#explain',/A1.*→.*E1/);
 await page.evaluate(()=>{reply({type:'stale'})});await click('#yes');await text('#activity',/Read headings again/);
 await click('#save');assert.deepEqual(await state(),original);
 await source(book,sheet,['Wrong column',long,'','Other',heading,heading],'port4');
 assert.equal(await q('#column').inputValue(),'');assert.equal(await q('#link').isDisabled(),true);
 await source(book,sheet,['Wrong column',long,'','Other',heading],'port5');
 await click('#link');await click('#yes');await click('#save');
 const moved=structuredClone(original);moved.nodes[0].link.column='E';
 assert.deepEqual(await state(),moved);await click('#open');await text('#review',/4 matching/);
 await click('#review button');await page.evaluate(()=>reply({type:'stale'}));await click('#yes');
 await text('#stats',/0 linked.*4 links to review/);
 for(const edit of [{column:'XFE'},{row:0},{workbook:'dir/work.xlsx'},{column:'B',heading:'different'},{heading:'\uD801'},{row:1048577}]){
   let bad=structuredClone(moved);Object.assign(bad.nodes[0].link,edit);
   await page.evaluate(copy=>reply({type:'opened',data:JSON.stringify(copy)}),bad);
   await text('#activity',/Invalid or unsupported/);await click('#save');assert.deepEqual(await state(),moved);
 }
 const movedHeadings=['Wrong column',long,'','Other',heading];
 await source(book,'Another sheet',movedHeadings,'port6');
 assert.equal(await q('#review button').count(),0);
 await source('Renamed.xlsx',sheet,movedHeadings,'port7');
 assert.equal(await q('#review button').count(),0);
 await click('#showNode');await pick('#nodePick','v1');
 assert.equal(await q('#column').inputValue(),'4');
 await click('#link');await text('#explain',/École.xlsx.*→.*Renamed.xlsx/);await click('#yes');
 await click('#save');const mixed=structuredClone(moved);mixed.nodes[0].link.workbook='Renamed.xlsx';
 assert.deepEqual(await state(),mixed);await click('#open');await text('#review',/1 matching/);
 await click('#review button');await click('#yes');await text('#stats',/1 linked.*3 links to review/);
 await source(book,sheet,movedHeadings,'port8');await text('#stats',/0 linked.*4 links to review/);
 await text('#review',/3 matching/);await click('#save');assert.deepEqual(await state(),mixed);
 await click('#blank');await source(book,sheet,['',''],'port9');
 await q('#row').fill('0');await q('#row').press('Tab');await click('#read');
 await click('#addall');await click('#save');const letters=await state();
 assert.deepEqual(letters.nodes.map(n=>[n.link.column,n.link.row,n.link.heading,n.time]),[['A',0,'',null],['B',0,'',null]]);
 await click('#open');await text('#review',/2 matching/);await click('#review button');await click('#yes');
 await text('#stats',/2 linked/);await click('#save');assert.deepEqual(await state(),letters);
 await click('#open');await text('#review',/2 matching/);
 await page.evaluate(()=>{window.delayRefresh=true;window.beforeRefresh=calls.filter(x=>x==='headers').length;});
 await click('#refresh');
 assert.equal(await q('#read').isDisabled(),true,'read held while the workbook list refreshes');
 assert.equal(await q('#tray button').count(),0);assert.equal(await q('#review button').count(),0);
 await page.evaluate(()=>{document.getElementById('read').click();reply({...ctx,row:0})});
 assert.equal(await page.evaluate(()=>calls.filter(x=>x==='headers').length===beforeRefresh),true);
 await click('#read');await text('#review',/2 matching/);
 await q('#row').fill('1');await q('#row').press('Tab');
 assert.equal(await q('#review button').count(),0,'old review action removed when the range changes');
 await click('#refresh');await page.evaluate(()=>reply({type:'error',message:'Workbook unavailable'}));
 assert.equal(await q('#refresh').isDisabled(),false);await page.evaluate(()=>{window.delayRefresh=false;});
 await click('#refresh');await click('#read');await text('#stats',/0 linked.*2 links to review/);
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
    ctx.revision=revision;ctx.workbook='Renamed.xlsx';ctx.sheet='Revised';ctx.sheets=['Revised'];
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
 // A deleted column leaves its link to review: nothing takes its place by itself.
 await page.evaluate(()=>{
   const m=ctx.library.models[1];m.diagram.nodes[2].link.workbook='Missing column · Renamed.xlsx';m.verified=m.verified.filter(id=>id!=='C');
   ctx.revision='five';reply({type:'stale'});reply({...ctx});
 });
 await text('#stats',/4 linked.*1 links to review/);await click('#read');
 assert.equal(await q('#review button').count(),0);
 // A diagram with unsaved changes stays when another workbook comes to the front, and has its links again on the way back.
 await title('Draft before workbook change');
 await page.evaluate(()=>reply({...ctx,bookId:'other'}));
 assert.equal(await q('#title').inputValue(),'Draft before workbook change');
 await text('#stats',/0 linked/);await text('#activity',/^Kept the diagram from Renamed\.xlsx\.$/);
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
 console.log('PASS no stale heading request, tray or review button during a delayed refresh, range change or refresh error');
 assert.deepEqual(errors,[]);
 console.log('PASS Unicode names and 512-unit headings, preserved file spelling, ambiguous and moved links, stale confirmations, rejected invalid addresses and unchanged model');
 console.log('PASS changed workbook or sheet needs explicit relinking, mixed-workbook links kept separately, letters-only row zero round trip');
 console.log('PASS editing, linking and review, grouping, time order, adjustment and cycle feedback, undo/redo, SVG, model round trip, 4 viewport sizes');
}finally{await b.close()}
})().catch(e=>{console.error(e.stack?.slice(0,1100));process.exitCode=1});
