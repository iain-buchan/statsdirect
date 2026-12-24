/* Windows host for the pinned Mac editor. Document state and multi-section undo
 * stay together; C# owns files, clipboard, printing, window lifetime and help.
 * The report is one editable region (#results) and each result is a block in it,
 * identified by its result id; the editor replaces, extends and reorders the
 * blocks for this host (StatsDirectReportEditor.replace/replaceEntries/extend). */
const entries=[],undo=[],redo=[];
// The most sections a report holds: what is added can always be saved and opened again (ReportNotebook and ReportNotebookImport agree).
// Counts in messages have a thousands separator (10,000), as on the Mac and in StatsDirect's other report messages
const MAXIMUM_ENTRIES=10000,sectionCount=n=>n.toLocaleString('en-GB');
const FULL='This report holds '+sectionCount(MAXIMUM_ENTRIES)+' sections, the most StatsDirect can save and open again. Save it and start a new report for further results.';
// Undo that would bring back more deleted sections than the report has room for (Codex's retest of dc510bdd)
const undoRefused=n=>'Nothing was undone: bringing back '+(n===1?'the deleted section':sectionCount(n)+' deleted sections')+' would take this report to '+sectionCount(entries.length+n)+' sections, more than the '+sectionCount(MAXIMUM_ENTRIES)+' StatsDirect can save and open again.';
// A defence for saving: a report of more sections than StatsDirect opens is never written (Codex's retest of dc510bdd)
function savable(){if(entries.length>MAXIMUM_ENTRIES)throw Error('This report has '+sectionCount(entries.length)+' sections, more than the '+sectionCount(MAXIMUM_ENTRIES)+' StatsDirect can open again, so it was not saved. Delete sections, then save it again.');}
let revision=0,editing=true;
const encode=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const post=m=>chrome.webview.postMessage(m);
// Each change tells C# the number of sections too, as a load does (render), so that it knows a full report without asking (batch runs)
// A section C# asked for is marked appended, so that C# stops counting it as on its way (ReportView.SectionsWithPending)
const changed=(appended=false)=>{revision++;post({action:'changed',revision,sections:entries.length,appended});};
// Help is a numeric context on Windows, kept with the entry: the block carries no data-help, so a saved report gets no help link (the
// shared exporter writes one from a help path, as the Mac has). The entry's name is the block's accessible label.
const entryHTML=e=>`<article class="report-entry" id="result-${e.id}" data-result-id="${e.id}" aria-label="${encode(e.title)}">${e.html}</article>`;
const entryOf=id=>entries.find(e=>e.id===id);
// The record of a result's run (its operation, data file, inputs as pointers, settings and results, as RunRecord writes it) travels with
// the entry: appended with it, kept through edits, undo and the saved report, and given back for the R script of the result
const isRecord=r=>!!r&&typeof r==='object'&&!Array.isArray(r);
const order=()=>entries.map(e=>e.id);
function history(){StatsDirectReportEditor.history(undo.length>0,redo.length>0);document.getElementById('empty').hidden=entries.length>0;}
function reveal(id){StatsDirectReportEditor.reveal(id);}
function replace(e){StatsDirectReportEditor.replace(e.id,entryHTML(e));}
function append(e,focusResult=false){
  entries.push(e);
  StatsDirectReportEditor.replaceEntries([{id:e.id,html:entryHTML(e)}],order());
  history();
  if(focusResult){
    const result=document.getElementById('result-'+e.id);
    document.getElementById('results').focus({preventScroll:true});
    getSelection().collapse(result,0);
    // Publish the new topic before replying, so native Help can use it immediately.
    tellContext();
  }
  reveal(e.id);
}
// More of a result into its block (a chart after its analysis): the block's current markup, then the more; the window stays at the result's start.
// It belongs to every version of the section, so Undo and Redo of the user's edits leave it there, and the next typing is a step of its own.
// If the section has just been deleted, the more waits in the history for an Undo.
function extend(id,html,record){
  const e=entryOf(id),steps=[...undo,...redo],held=steps.flatMap(step=>step.deletions).map(d=>d.entry).filter(entry=>entry.id===id);
  if(!e&&!held.length)throw Error('No such result.');
  if(e){
    const block=document.getElementById('result-'+id);if(block)e.html=StatsDirectReportEditor.serialize(block);
    e.html+=html;if(!StatsDirectReportEditor.extend(id,html))replace(e);
  }
  for(const entry of held)entry.html+=html;
  if(isRecord(record))for(const entry of e?[e,...held]:held)entry.record=record;
  for(const step of steps)for(const c of step.changes)if(c.id===id){c.suffix=(c.suffix??'')+html;step.typing=false;}
  history();if(e)reveal(id);
}
function discardEntry(id){const i=entries.findIndex(e=>e.id===id);if(i>=0)entries.splice(i,1);StatsDirectReportEditor.replaceEntries([],order());}
function edits(values,typing=false,removeIDs=[]){
  if(!Array.isArray(values)||values.length>entries.length||new Set(values.map(v=>v.id)).size!==values.length)return;
  if(!Array.isArray(removeIDs)||new Set(removeIDs).size!==removeIDs.length||removeIDs.some(id=>!entryOf(id)||values.some(v=>v.id===id)))return;
  const changes=[];
  for(const v of values){const e=entryOf(v.id);if(!e||typeof v.html!=='string'||v.html.length>30_000_000)return;if(e.html!==v.html)changes.push({id:e.id,before:e.html,after:v.html});}
  const deletions=entries.flatMap((entry,index)=>removeIDs.includes(entry.id)?[{entry:structuredClone(entry),index}]:[]);
  if(!changes.length&&!deletions.length)return;
  const last=undo.at(-1),now=Date.now();
  if(typing&&!deletions.length&&last?.typing&&!last.deletions.length&&changes.length===1&&last.changes.length===1&&last.changes[0].id===changes[0].id&&now-last.time<1000&&!redo.length){last.changes[0].after=changes[0].after;last.time=now;}
  else undo.push({changes,deletions,typing,time:now,created:pendingText&&changes.some(c=>c.id===pendingText.id)?pendingText:null});
  pendingText=null;
  while(undo.length>50||(undo.length>1&&undo.reduce((n,t)=>n+t.changes.reduce((m,c)=>m+c.before.length+c.after.length,0)+t.deletions.reduce((m,d)=>m+d.entry.html.length,0),0)>30_000_000))undo.shift();
  redo.length=0;for(const c of changes)entryOf(c.id).html=c.after;
  for(const d of deletions)discardEntry(d.entry.id);
  changed();history();
}
// The target of a right-click, for the context menu that C# shows: the result under the pointer and its help topic, whether text is
// selected, whether the place is editable, and the chart there (the editor records it as the menu opens and keeps the chart for
// Save chart as SVG or PNG: StatsDirectReportEditor.chartImage gives its markup as other programs read it, or a PNG).
let contextTarget={};
window.statsDirectReportHost={post(m){
  switch(m.action){
    case 'editing':editing=!!m.value;break;
    case 'editBody':edits([{id:m.resultID,html:m.html}],m.typing);break;
    case 'editBodies':edits(m.edits,false,m.remove??[]);break;
    case 'context':{const result=entryOf(m.resultId);contextTarget={resultId:m.resultId??null,helpContextId:result?.helpContextId??0,operation:result?.operation??'',hasRecord:isRecord(result?.record),chart:!!m.picture,chartKind:m.chartKind??null,diagram:!!m.diagram,hasSelection:!!m.hasSelection,editable:!!m.editable,picture:!!m.picture,pictureWidth:m.pictureWidth??null};break;}
    // A full report adds nothing and says why; it is not marked changed (Codex's retest of f7995dbe)
    case 'addText':if(entries.length>=MAXIMUM_ENTRIES){post({action:'transferNotice',text:FULL});break;}append({id:crypto.randomUUID(),title:'Text',operation:'',helpContextId:0,html:'<p>Enter your text here.</p>'});StatsDirectReportEditor.setEditing(true);changed();break;
    case 'undoText':case 'redoText':{
      // Refused before anything changes: an Undo whose deleted sections no longer fit leaves the report, its history, revision and
      // unsaved state as they were, and says why. Redo can also recreate the first note.
      const back=m.action==='undoText',t=(back?undo:redo).at(-1);if(!t)break;
      if(back&&entries.length+t.deletions.length>MAXIMUM_ENTRIES){post({action:'transferNotice',text:undoRefused(t.deletions.length)});break;}
      if(!back&&t.created&&entries.length>=MAXIMUM_ENTRIES){post({action:'transferNotice',text:FULL});break;}
      (back?undo:redo).pop();(back?redo:undo).push(t);
      const restored=[];
      if(t.created){
        if(back)discardEntry(t.created.id);
        else entries.unshift({...t.created});
      }
      if(back)for(const d of t.deletions){const at=Math.min(d.index,entries.length),e=structuredClone(d.entry);entries.splice(at,0,e);restored.push({id:e.id,html:entryHTML(e)});}
      else for(const d of t.deletions)discardEntry(d.entry.id);
      for(const c of t.changes){const e=entryOf(c.id);if(e){e.html=(back?c.before:c.after)+(c.suffix??'');restored.push({id:e.id,html:entryHTML(e)});}}
      StatsDirectReportEditor.replaceEntries(restored,order());
      changed();history();break;
    }
    // A diagram from the Graphical Model Designer, double-clicked: its picture carries it, and C# opens it there
    case 'editDiagram':post({action:'editDiagram',diagram:m.diagram});break;
    case 'clipboard':case 'transferNotice':post(m);break;
  }
}};
function render(){pendingText=emptyPaste=null;document.getElementById('results').replaceChildren();StatsDirectReportEditor.replaceEntries(entries.map(e=>({id:e.id,html:entryHTML(e)})),order());history();post({action:'sections',count:entries.length});}
function snapshot(){for(const e of entries){const block=document.getElementById('result-'+e.id);if(block)e.html=StatsDirectReportEditor.serialize(block);}return {version:1,entries:structuredClone(entries),revision};}
// The result the selection or focus is in, for F1 and the ribbon's Help: told to C# as it changes
const resultAt=node=>{const el=node?.nodeType===1?node:node?.parentElement;return el?.closest?.('.report-entry')?.dataset.resultId??null;};
function currentHelpContext(){const sel=getSelection();const id=resultAt(sel?.rangeCount?sel.anchorNode:null)??resultAt(document.activeElement);return entryOf(id)?.helpContextId??0;}
let toldContext=null;
function tellContext(){const context=currentHelpContext();if(context===toldContext)return;toldContext=context;post({action:'context',context});}
document.addEventListener('selectionchange',tellContext);
document.addEventListener('focusin',tellContext);
// A key can start a composition without committing anything. Give the report
// focus first, then add a text section only when the browser actually inserts.
let pendingText=null,emptyPaste=null;
function startText(){
  if(entries.length||!editing)return;
  pendingText={id:crypto.randomUUID(),title:'Text',operation:'',helpContextId:0,html:'<p><br></p>'};
  append({...pendingText});
  const root=document.getElementById('results');
  root.focus({preventScroll:true});getSelection().collapse(root.querySelector('p'),0);
}
function abandonEmptyText(){
  if(!pendingText)return;
  const id=pendingText.id;pendingText=null;
  discardEntry(id);history();
}
document.addEventListener('keydown',event=>{
  if(entries.length||!editing||event.defaultPrevented||event.isComposing||document.activeElement!==document.body)return;
  if(event.key.length===1||['Enter','Dead','Process'].includes(event.key))document.getElementById('results').focus({preventScroll:true});
});
document.addEventListener('beforeinput',event=>{
  if(!event.defaultPrevented&&event.target.id==='results'&&event.inputType.startsWith('insert'))startText();
});
document.addEventListener('compositionstart',event=>{if(event.target.id==='results')startText();});
document.addEventListener('compositionend',event=>{if(!event.data&&event.target.id==='results')abandonEmptyText();});
document.addEventListener('paste',event=>{
  if(!entries.length&&editing&&event.target.id==='results'){
    event.preventDefault();post({action:'clipboard',command:'paste'});
  }
});
window.WindowsReport={async run(request){
  try {let value;
    switch(request.method){
      case 'cleanResult':{
        // A result made by another window of StatsDirect passes through the ordinary HTML importer before the host appends it
        // as one section. The importer changes nothing silently here: a warning refuses the result.
        const converted=JSON.parse(await StatsDirectReportImport.convert({html:request.args.html}));
        if(converted.warnings.length || !converted.html.trim())throw Error('Could not import the complete result.');
        value=converted.html;break;
      }
      case 'append':{
        // Refused before anything changes: the host keeps an unchanged report unchanged (unchanged:true in the reply)
        if(entries.length>=MAXIMUM_ENTRIES)throw Object.assign(Error(FULL),{unchanged:true});
        const {focusResult,namespaceCharts,...entry}=request.args;
        if(!isRecord(entry.record))delete entry.record;
        if(namespaceCharts && /<svg\b/i.test(entry.html)){
          const fragment=document.createElement('template');
          fragment.innerHTML=entry.html;
          StatsDirectReportEditor.namespaceSvgIDs(fragment.content);
          entry.html=fragment.innerHTML;
        }
        append(entry,focusResult);changed(true);value=true;break;
      }
      case 'extend':extend(request.args.id,request.args.html,request.args.record);changed();value=true;break;
      case 'record':{const e=entryOf(request.args.id);if(!e)throw Error('No such result.');value={title:e.title,operation:e.operation,record:isRecord(e.record)?e.record:null};break;}
      case 'analysisResults':{
        const {offset,includeResultIds,latestOnly}=request.args;
        if(!Number.isSafeInteger(offset)||offset<0)throw Error('Choose a non-negative result offset.');
        const analyses=entries.filter(e=>e.operation||isRecord(e.record)||e.title==='R output').reverse();
        // For a one-question grant, do not read the text of the other report entries.
        const results=(latestOnly===true?analyses.slice(0,1):analyses.slice(offset,offset+4)).map(e=>{
          const block=document.getElementById('result-'+e.id);
          const text=block?.innerText.trim()??'';
          return {title:e.title.slice(0,200),operation:e.operation.slice(0,200),text:text.slice(0,6000),truncated:text.length>6000,
            ...(includeResultIds?{id:e.id}:{})};
        });
        const next=offset+results.length;
        value=latestOnly===true?{results,chartImagesIncluded:false}:
          {total:analyses.length,offset,nextOffset:next<analyses.length?next:null,results,chartImagesIncluded:false};
        break;
      }
      case 'chartImage':value=await StatsDirectReportEditor.chartImage(request.args.format,request.args.scale);break;
      case 'snapshot':value=snapshot();break;
      case 'notebook':{
        savable();const state=snapshot(),portable=await StatsDirectReportExport.notebook({title:request.args.title});
        if(state.revision!==revision)throw Error('The report changed while the notebook was being prepared. Please export again.');
        if(portable.entries.length!==state.entries.length)throw Error('The report sections could not be exported.');
        state.entries.forEach((entry,index)=>Object.assign(entry,portable.entries[index]));
        value={...state,reportHtml:portable.html};break;
      }
      case 'contextTarget':value=contextTarget;break;
      case 'contextDiagram':value=StatsDirectReportEditor.contextDiagram();break;
      // The result for the toolbar's R button: the one the selection or focus is in, else the latest with a record of its run; none in a report with neither
      case 'currentTarget':{const sel=getSelection();const at=resultAt(sel?.rangeCount?sel.anchorNode:null)??resultAt(document.activeElement);const latest=entries.findLast(e=>isRecord(e.record))?.id??null;const e=entryOf(at??latest);value={resultId:e?e.id:null,how:e?(at?'selection':'latest'):'none',title:e?.title??null,operation:e?.operation??'',hasRecord:isRecord(e?.record)};break;}
      case 'selectResult':StatsDirectReportEditor.selectResult(request.args.id);value=true;break;
      case 'selectAll':StatsDirectReportEditor.selectAll();value=true;break;
      case 'loadNotebook':{
        const imported=JSON.parse(await StatsDirectReportImport.notebook(request.args));
        // notebook() sanitizes all sections before any live report is replaced.
        const clean=imported.entries.map(e=>({id:crypto.randomUUID(),title:String(e.title??'Report'),operation:String(e.operation??''),helpContextId:Number.isSafeInteger(e.helpContextId)?e.helpContextId:0,html:e.html,...(isRecord(e.record)?{record:e.record}:{})}));
        entries.splice(0,entries.length,...clean);undo.length=redo.length=0;render();StatsDirectReportEditor.setEditing(true);revision=0;
        value={...snapshot(),importWarnings:imported.warnings};break;
      }
      case 'preview':StatsDirectReportEditor.setEditing(false);document.body.classList.add('chart-preview');value=true;break;
      case 'command':StatsDirectReportEditor.command(request.args.name,request.args.value);value=true;break;
      case 'load':{
        const incoming=request.args.entries??[{id:crypto.randomUUID(),title:request.args.title,operation:'',helpContextId:0,html:request.args.html}];
        if(!Array.isArray(incoming))throw Error('Invalid report entries.');
        if(incoming.length>MAXIMUM_ENTRIES)throw Error('This report has '+sectionCount(incoming.length)+' sections, more than the '+sectionCount(MAXIMUM_ENTRIES)+' StatsDirect can open. The file is unchanged: open it in a web browser to read or copy it.');
        const clean=[],importWarnings=[];
        // No imported markup enters the editor until EVERY section is sanitized.
        for(const e of incoming){const converted=JSON.parse(await StatsDirectReportImport.convert({html:e.html,pictures:request.args.pictures??[],legacy:request.args.legacy===true}));importWarnings.push(...converted.warnings);const entry={id:crypto.randomUUID(),title:String(e.title??'Report'),operation:String(e.operation??''),helpContextId:Number.isSafeInteger(e.helpContextId)?e.helpContextId:0,html:converted.html};if(isRecord(e.record))entry.record=e.record;clean.push(entry);}
        entries.splice(0,entries.length,...clean);undo.length=redo.length=0;render();StatsDirectReportEditor.setEditing(true);revision=0;value={...snapshot(),importWarnings:[...new Set(importWarnings)]};break;
      }
      case 'export':{
        if(request.args.format==='html')savable();const state=snapshot();value=await StatsDirectReportExport.capture({format:request.args.format,title:request.args.title});
        if(request.args.format==='html'){
          // The editable entry metadata must contain the same resolved styles
          // as the visible export. Raw editor classes may depend on stylesheets
          // or ancestor selectors that are unavailable when loading each entry.
          const exported=new DOMParser().parseFromString(value,'text/html');
          const blocks=[...exported.querySelectorAll('.report-entry')];
          if(blocks.length!==state.entries.length)throw Error('The report sections could not be saved.');
          state.entries.forEach((entry,index)=>entry.html=blocks[index].innerHTML);
          const metadata=JSON.stringify(state).replaceAll('<','\\u003c');
          value=value.replace('<head>','<head><meta name="statsdirect-report-format" content="1">').replace('</body>',`<script type="application/json" id="statsdirect-report-data">${metadata}</script></body>`);
        }value={content:value,revision:state.revision};break;
      }
      case 'prepareClipboard':value=StatsDirectReportEditor.prepareClipboard(!!request.args.cut);break;
      case 'officeClipboard':value=await StatsDirectReportExport.clipboard({fragment:request.args.html,nativeImage:true});break;
      case 'cut':value=StatsDirectReportEditor.cutPrepared(request.args.token);break;
      case 'preparePaste':
        emptyPaste=!entries.length&&editing?crypto.randomUUID():null;
        value=emptyPaste?{token:emptyPaste}:StatsDirectReportEditor.preparePaste();break;
      case 'paste':{
        let {token,payload}=request.args;
        if(emptyPaste&&token===emptyPaste){
          emptyPaste=null;
          if(entries.length||!editing){value=false;break;}
          startText();token=StatsDirectReportEditor.preparePaste()?.token;
        }
        value=StatsDirectReportEditor.pastePrepared(token,payload);
        if(!value)abandonEmptyText();
        break;
      }
      default:throw Error('Unknown report command.');
    }
    window.WindowsReportToolbar?.refresh();
    post({action:'reply',id:request.id,value:value??null});
  }catch(error){post({action:'reply',id:request.id,error:String(error.message??error),unchanged:error?.unchanged===true});}
}};
