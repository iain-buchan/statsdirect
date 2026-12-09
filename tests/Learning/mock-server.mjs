import readline from 'node:readline';
import {appendFileSync,existsSync,readFileSync} from 'node:fs';
import {join} from 'node:path';
let loggedIn=false,sequence=0;const turns=new Map(),threadTools=new Map(),responses=new Map();
const workspaceProbePath=process.argv[2]==='--workspace-policy-probe'?process.argv[3]:null;
const analysisTracePath=process.argv[2]==='--worksheet-analysis-probe'?process.argv[3]:null;
const probe=record=>{if(workspaceProbePath)appendFileSync(workspaceProbePath,JSON.stringify({pid:process.pid,...record})+'\n');};
const mockArguments=process.argv.slice(4);
const accountGatePrefix='--account-gate=';
const accountGate=mockArguments.find(value=>value.startsWith(accountGatePrefix))?.slice(accountGatePrefix.length);
let accountReads=0;
const workspacePinArgument=mockArguments.find(value=>value.startsWith('forced_chatgpt_workspace_id='));
const workspacePin=workspacePinArgument?JSON.parse(workspacePinArgument.split('=',2)[1]):null;
const wrongWorkspaceUrl=mockArguments.includes('--wrong-workspace-url');
const wrongCachedWorkspace=mockArguments.includes('--cached-account-wrong-workspace');
const missingCachedWorkspace=mockArguments.includes('--cached-account-missing-workspace');
const otherWorkspace='33333333-3333-4333-8333-333333333333';
if(wrongCachedWorkspace||missingCachedWorkspace)loggedIn=true;
if(workspaceProbePath)probe({event:'launch',arguments:mockArguments,config:readFileSync(join(process.env.CODEX_HOME,'config.toml'),'utf8')});
const out=v=>process.stdout.write(JSON.stringify(v)+'\n');
async function readFullHelpForProbe(call) {
  const topic='references/reference_list.htm';
  const firstReply=await call('statsdirect_read_help_topic',{topic});
  const first=firstReply.success?JSON.parse(firstReply.contentItems[0].text):null;
  const continuationReply=Number.isInteger(first?.nextOffset)
    ? await call('statsdirect_read_help_topic',{topic,offset:first.nextOffset}) : null;
  const continuation=continuationReply?.success?JSON.parse(continuationReply.contentItems[0].text):null;
  const invalid=await call('statsdirect_read_help_topic',{topic:'basics/unknown-help-topic.htm'});
  return {
    topic:first?.topic,
    url:first?.url,
    introductoryText:first?.text?.includes('Nonparametric inference for a family of counting processes')??false,
    continued:first?.nextOffset>2400 && continuation?.offset===first.nextOffset &&
      continuation?.topic===topic && continuation.text.length>2400 && continuation.text!==first.text,
    invalidRejected:!invalid.success
  };
}
readline.createInterface({input:process.stdin}).on('line',line=>{
 if(analysisTracePath)appendFileSync(analysisTracePath,line+'\n');
 const q=JSON.parse(line); if(!q.method){probe({event:'response'});const f=responses.get(q.id);if(f){responses.delete(q.id);f(q.result);}return;}
 probe({event:'request',method:q.method});
 const p=q.params??{};const result=v=>out({id:q.id,result:v});
 switch(q.method){
 case 'initialize':result({});break;
 case 'account/read': {
   const readAccount=()=>result({account:loggedIn?{type:'chatgpt',email:'mock@example.invalid',planType:'test'}:null,
     workspaceRouting:loggedIn&&workspacePin&&!missingCachedWorkspace?{chatgptAccountId:wrongCachedWorkspace?otherWorkspace:workspacePin}:undefined});
   if (!accountGate) { readAccount(); break; }
   const read=++accountReads;
   const gate=setInterval(()=>{
     if(!existsSync(accountGate+'-'+read))return;
     clearInterval(gate);
     if(read===1)out({id:q.id,error:{message:'Mock account check failed'}});
     else { loggedIn=true; readAccount(); }
   },25);
   break;
 }
 case 'account/login/start':{
   const url=new URL('https://auth.openai.com/mock-test');
   if(workspacePin)url.searchParams.set('allowed_workspace_id',wrongWorkspaceUrl?otherWorkspace:workspacePin);
   loggedIn=!wrongWorkspaceUrl;result({loginId:'mock-login',authUrl:url.href});
   setTimeout(()=>out({method:'account/login/completed',params:{loginId:'mock-login',success:loggedIn}}),20);break;}
 case 'account/login/cancel':result({});break;
 case 'account/logout':loggedIn=false;result({});break;
 case 'thread/start':{const id='thread-'+(++sequence);threadTools.set(id,p.dynamicTools??[]);result({thread:{id},model:'mock-no-network'});break;}
 case 'turn/start':{
   const id='turn-'+(++sequence);result({turn:{id}});const text=p.input[0].text;
   const request=JSON.parse(text.slice(text.indexOf('\n')+1));
   const lastQuestion=request.conversation.at(-1).text.replace(/^\[Lesson context: [^\n]*\]\n/,'');
   const reply=async()=>{
     if(text.includes('FORCE_ERROR')){out({method:'turn/completed',params:{threadId:p.threadId,turn:{id,status:'failed',error:{message:'401 SECRET_SHOULD_NOT_BE_SHOWN'}}}});return;}
     let answer='Mock answer: paired observations need paired analysis.\n```r\nx <- c(1,2,3)\nmean(x)\n```';
     const question=lastQuestion;
     if(analysisTracePath && question==='yes please') {
       const reference=JSON.parse(request.referenceContext);
       const asked=reference.openingQuestion==='Do you want me to help you analyse your data?';
       const guided=reference.methodSelection?.text?.includes('goal');
       answer=asked&&guided
         ? 'What would you like to find out from your data? For example, are you comparing groups or looking at a relationship?'
         : 'The opening offer or Method Selection guide was missing.';
     }
     if(question==='WORKSPACE_POLICY_TOOL_PROBE'){
       await new Promise(resolve=>{const rid='tool-'+(++sequence);responses.set(rid,resolve);out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool:'statsdirect_method_help',arguments:{}}});});
     }
     if(question==='PEFR_CONTEXT') {
       const sample=readFileSync(new URL('ai-pefr.R',import.meta.url),'utf8');
       answer='Use the shared paired data.\n```r\n'+sample.split('\n')[0]+'\n```\nThen analyse and plot:\n```r\n'+sample.split('\n').slice(1).join('\n')+'\n```';
     }
     if(question==='PEFR_CONTEXT_SESSION') answer='Use the shared paired data.\n```r\nd <- before - after\n```\nThen analyse:\n```r\nprint(t.test(before, after, paired = TRUE))\nprint(t.test(d, mu = 0))\n```';
     if(question==='PEFR_FOLLOWUP') answer='Continue with the same differences.\n```r\nstopifnot(length(d) == 9)\nprint(mean(d))\n```';
     // A reply that never finishes: one completed R block has arrived when the user stops it.
     if(question==='SCRIPT_AI_STOP_AFTER_CODE') {
       out({method:'item/agentMessage/delta',params:{threadId:p.threadId,turnId:id,itemId:'reply',delta:'A first step.\n```r\nstopped_reply_ran <- TRUE\n```\nAnd then'}});
       return;
     }
     if(question==='LOCAL_CONTEXT_PRIVACY') answer=text.includes('LOCAL_REPLAY_ONLY')?'PRIVATE_SNAPSHOT_LEAK':'LOCAL_METADATA_EXCLUDED';
     if(question.startsWith('TRE_GUIDANCE_PROBE')) {
       const tools=threadTools.get(p.threadId).map(t=>t.name);
       const call=(tool,args)=>new Promise(resolve=>{const rid='tool-'+(++sequence);responses.set(rid,resolve);out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});});
       const workspace=await call('statsdirect_workspace',{});
       const documents=workspace.success?JSON.parse(workspace.contentItems[0].text).documents:[];
       const workbook=documents.find(doc=>doc.title==='TRE_PRIVATE_WORKBOOK');
       const read=await call('statsdirect_read_data',{documentId:workbook?.documentId??'unapproved',firstRow:2,lastRow:2,columns:[0]});
       answer=JSON.stringify({request,tools,canReadData:read.success,value:read.success?JSON.parse(read.contentItems[0].text).columns[0].values[0]:null});
     }
     if(question==='ALL_OPEN_WORKBOOKS') {
       const call=(tool,args)=>new Promise(resolve=>{const rid='tool-'+(++sequence);responses.set(rid,r=>resolve(r.success?JSON.parse(r.contentItems[0].text):{error:r.contentItems[0].text}));out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});});
       const scope=await call('statsdirect_workspace',{}),books=scope.documents.filter(d=>d.kind==='grid'),reads=[];
       for(const book of books) reads.push(await call('statsdirect_read_data',{documentId:book.documentId,firstRow:2,lastRow:2,columns:[0]}));
       answer=JSON.stringify({scopeIds:books.map(b=>b.documentId),readIds:reads.map(d=>d.documentId),titles:reads.map(d=>d.workbook),values:reads.map(d=>d.columns?.[0]?.values?.[0]),datasetIds:reads.map(d=>d.datasetId)});
     }
     if(question==='TRE_WORKSHEET_REPORT_INTERPRET' || question==='Show me a Bayesian alternative'
        || question==='Show me a Bayesian alternative with a 90% credible interval.'
        || question==='Show me a Bayesian analysis of the paired differences in the selected columns.'
        || question.startsWith('Yes, read the report and interpret the results of the ')) {
       const tool='statsdirect_read_report_results';
       const call=args=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,resolve);
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const available=threadTools.get(p.threadId).some(entry=>entry.name===tool);
       const response=await call({});
       const first=response.success ? JSON.parse(response.contentItems[0].text) : null;
       const continuation=Number.isInteger(first?.nextOffset) ? await call({offset:first.nextOffset}) : null;
       const second=continuation?.success ? JSON.parse(continuation.contentItems[0].text) : null;
       const foreignReportAccepted=available && (await call({reportId:'another-report'})).success;
       const negativeOffsetAccepted=available && (await call({offset:-1})).success;
       answer=JSON.stringify({available,first,second,foreignReportAccepted,negativeOffsetAccepted});
     }
     // A forced retry: the selection, or rows 2-6 (1-6 with the headings), then a wider read of all nine PEFR pairs. The code
     // uses the wider read if it was served, else the first. The reply reports what each read returned, never its values.
     if(question.startsWith('PEFR_BOUND_')) {
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,r=>resolve(r.success ? {ok:true,data:JSON.parse(r.contentItems[0].text)} : {ok:false,text:r.contentItems[0].text}));
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const book=(await call('statsdirect_workspace',{})).data.documents.find(d=>d.kind==='grid');
       const sheetIndex=book.worksheet.sheets.find(s=>s.name==='Parametric').index;
       const read=(firstRow,lastRow)=>call('statsdirect_read_data',{documentId:book.documentId,sheetIndex,columns:[0,1],firstRow,lastRow});
       const headings=question.startsWith('PEFR_BOUND_HEADINGS');
       const first=question.startsWith('PEFR_BOUND_SELECTION') ? await call('statsdirect_read_data',{documentId:book.documentId})
         : await read(headings ? 1 : 2,6);
       const second=await read(2,10);
       const used=second.ok ? second.data : first.ok ? first.data : null;
       const skip=used===first.data && headings ? '[-1L]' : '';
       const r=used ? 'pair <- .statsdirect_data[['+JSON.stringify(used.datasetId)+']]\nfit <- t.test(as.numeric(pair$column_0'+skip+'), as.numeric(pair$column_1'+skip+'), paired=TRUE)\nprint(fit)'
         : 'mean(2:4)';
       const outcome=result=>result.ok ? {served:result.data.range,rows:result.data.rowCount} : {refused:result.text};
       answer='Retry '+JSON.stringify({first:outcome(first),second:outcome(second)})+'\n```r\n'+r+'\n```';
     }
     respond: if(question.startsWith('PEFR_ROWS_')) {
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,r=>resolve(r.success ? JSON.parse(r.contentItems[0].text) : null));
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const book=(await call('statsdirect_workspace',{})).documents.find(d=>d.kind==='grid');
       const sheetIndex=book.worksheet.sheets.find(s=>s.name==='Parametric').index;
       const withHeadings=question==='PEFR_ROWS_WITH_HEADINGS';
       const read=lastRow=>call('statsdirect_read_data',{documentId:book.documentId,sheetIndex,columns:[0,1],firstRow:withHeadings ? 1 : 2,lastRow});
       const preview=await read(6);
       if(!preview){answer='READ_REFUSED';break respond;}
       const full=question.endsWith('_REREAD') ? await read(preview.rowCoverage?.lastDataRow ?? 6) : null;
       const used=question==='PEFR_ROWS_FULL_REREAD' ? full : preview;
       const binding=question==='PEFR_ROWS_POSITIONAL_REREAD'
         ? '# Second read .statsdirect_data[['+JSON.stringify(full.datasetId)+']]\npair <- .statsdirect_data[[1]]'
         : 'pair <- .statsdirect_data[['+JSON.stringify(used.datasetId)+']]';
       const r=question==='PEFR_ROWS_INDEPENDENT' ? 'mean(2:4)'
         : withHeadings ? binding+'\nfit <- t.test(as.numeric(pair$column_0[-1L]), as.numeric(pair$column_1[-1L]), paired=TRUE)'
         : binding+'\nfit <- t.test(pair$column_0, pair$column_1, paired=TRUE)';
       answer='Paired comparison.\n```r\n'+r+'\n```';
     }
     if(question.startsWith('WORKSHEET_AI_') || question==='What is the mean age?') {
       if(question==='WORKSHEET_AI_RECEIPT_STOP_BEFORE_READ') return;
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,resolve);
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const help=await call('statsdirect_search_help',{query:'worksheet'});
       const fullHelp=question==='WORKSHEET_AI_WITHOUT_SHARING'||question==='WORKSHEET_AI_RESTRICTED'
         ? await readFullHelpForProbe(call) : null;
       const scope=await call('statsdirect_workspace',{});
       const documents=scope.success?JSON.parse(scope.contentItems[0].text).documents:[];
       const keepDelivered=question==='WORKSHEET_AI_RECEIPT_KEEPS_DELIVERED';
       const transportLimit=question==='WORKSHEET_AI_RECEIPT_TRANSPORT_LIMIT'||keepDelivered;
       const delivered=keepDelivered
         ? await call('statsdirect_read_data',{documentId:documents[0]?.documentId??'unapproved',firstRow:2,lastRow:4,columns:[0]})
         : null;
       const read=await call('statsdirect_read_data',{documentId:documents[0]?.documentId??'unapproved',firstRow:2,lastRow:4,columns:[transportLimit?2:0]});
       if(question==='WORKSHEET_AI_RECEIPT_STOP_AFTER_READ') return;
       if(question==='WORKSHEET_AI_RECEIPT_STOP_AFTER_TEXT') {
         out({method:'item/agentMessage/delta',params:{threadId:p.threadId,turnId:id,itemId:'reply',delta:'Partial reply after a worksheet read.'}});
         return;
       }
       if(question==='WORKSHEET_AI_RECEIPT_FAIL_AFTER_READ') {
         out({method:'turn/completed',params:{threadId:p.threadId,turn:{id,status:'failed',error:{message:'Mock reply failed after a worksheet read.'}}}});
         return;
       }
       if(transportLimit) {
         answer=JSON.stringify({read:read.success,delivered:delivered?.success??false,error:read.success?'':read.contentItems[0].text});
       } else if((question==='WORKSHEET_AI_R_ANSWER' || question==='WORKSHEET_AI_R_PRIOR_ANSWER' || question==='What is the mean age?') && read.success) {
         const data=JSON.parse(read.contentItems[0].text);
         const values=data.columns[0].values;
         const mean=values.reduce((sum,value)=>sum+value,0)/values.length;
         const age='age <- .statsdirect_data[['+JSON.stringify(data.datasetId)+']]$column_0\n';
         const followsEarlierAnswer=request.conversation.some(message=>message.role==='assistant' && message.text.startsWith('The median age'));
         answer=question==='WORKSHEET_AI_R_ANSWER' && !followsEarlierAnswer
           ? 'The earlier reply is missing from the conversation.'
           : question==='WORKSHEET_AI_R_PRIOR_ANSWER'
           ? 'The median age is the middle of the sorted values.\n```r\n'+age+'earlier_answer_only <- TRUE\nprint(median(age))\n```'
           : 'The mean age is '+mean+' across '+values.length+' worksheet values.\n```r\n'+age+'cat("Mean age: ", mean(age), "\\n", sep = "")\nplot(age, ylab = "Age")\n```';
       } else {
         const edit=question==='WORKSHEET_AI_DEPRECATED_EDIT'
           ? await call('statsdirect_propose_worksheet_edit',{range:'B1:B3',values:[['Age band'],['=2+2'],[null]],description:'Try the old worksheet tool'})
           : null;
         answer=JSON.stringify({
           help:help.success?help.contentItems[0].text:'',
           fullHelp,
           ids:documents.map(d=>d.documentId),
           read:read.success,
           editAttempted:edit!==null,
           editAccepted:edit?.success??false,
           toolNames:threadTools.get(p.threadId).map(t=>t.name)
         });
       }
     }
     const clarificationStart='TRE_WORKSHEET_ANALYSIS_CLARIFY';
     const clarificationSteps=new Map([
       [clarificationStart,'goal'],
       ['I want to assess agreement between measurements.','scale'],
       ['My investigation is a comparison of two independent groups.','scale'],
       ['My investigation is a comparison of response of a group under different conditions.','scale'],
       ['My outcome is measured on an interval or ratio scale.','design'],
       ['My outcome is measured on an ordinal scale.','design'],
       ['The measurements are matched on the same people or units.',null]
     ]);
     const worksheetClarification=clarificationSteps.has(question) && request.conversation.some(message=>
       message.role==='user' && message.text===clarificationStart);
     const worksheetScaleDesigns=new Map([
       ['I measured each patient before and after. Which analysis should I use?','paired'],
       ['Remind me what interval or ratio means for these measurements.',null],
       ['I have two unrelated patient groups. Which analysis should I use?','independent'],
       ['Which analysis should I use for this outcome?',null]
     ]);
     const analysisDemo=question==='Compare my two paired measurements using a paired t test';
     // Method selection progress, as in StatsDirect for Mac: a card for a detail the user has already answered on a button
     // is not shown again, and the tool returns the confirmed answer. The fixture reads the tool results from the trace.
     const nominalScale='My outcome is measured on a nominal scale without order.';
     const intervalScale='My outcome is measured on an interval or ratio scale.';
     const associationGoal='My investigation is the relationship between two variables measured on the same group.';
     const repeatedDesign='The observations are repeated over more than two occasions or grouped within clusters. Ask which applies if needed.';
     const selectionRestart='TRE_METHOD_SELECTION_RESTART',selectionDesign='TRE_METHOD_SELECTION_DESIGN';
     const pairedCategories='Yes, both conditions use the same two categories.';
     const confirmedDetails=()=>{try{return JSON.parse(request.referenceContext).confirmedStudyDetails??[];}catch{return [];}};
     // After I'm not sure on the investigation card the user describes the study. An assistant that asks for the goal card
     // again is refused it (the fixture reads the tool results from the trace), and the description of the same patients
     // before and after moves on to the paired size and distribution card. StatsDirect for Mac's mock does the same.
     if(question==='I measured blood pressure in the same patients before and after treatment and want to know whether it changed.') {
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,resolve);
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       await call('statsdirect_clarify_worksheet_analysis',{dimension:'goal'});
       await call('statsdirect_choose_worksheet_t_test',{design:'paired'});
       answer='You measured the same patients twice, so this is a comparison of response of a group under different conditions. Review the card below.';
     }
     // I'm not sure on the scale or design card, and a description that leaves the investigation open: an assistant that asks
     // for the same card again is refused it and asks about a concrete feature of the study instead. The typed answer about
     // blood pressures moves on to the paired size and distribution card. StatsDirect for Mac refuses the repeated card too.
     const unsureScale='I am not sure of the measurement scale. Help me identify it.';
     const unsureDesign='I am not sure how the observations are related. Help me identify the study design.';
     const scaleDetail='They are blood pressures in mmHg.';
     const vagueStudy='I measured something in my patients and want to learn about it.';
     if([unsureScale,unsureDesign,scaleDetail,vagueStudy].includes(question)) {
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,resolve);
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const clarify=dimension=>call('statsdirect_clarify_worksheet_analysis',{dimension});
       if(question===unsureScale) { await clarify('scale'); answer='Is each value a measurement in units, such as a blood pressure in mmHg?'; }
       else if(question===unsureDesign) { await clarify('design'); answer='Was each person measured once, or more than once?'; }
       else if(question===vagueStudy) { await clarify('goal'); answer='Were the same patients measured more than once?'; }
       else {
         await clarify('scale');
         await call('statsdirect_choose_worksheet_t_test',{design:'paired'});
         answer='A blood pressure in mmHg is on an interval scale. Review the card below.';
       }
     }
     if([nominalScale,associationGoal,repeatedDesign,selectionRestart,selectionDesign,pairedCategories].includes(question)
       || (question===intervalScale && confirmedDetails().includes(associationGoal))) {
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,resolve);
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const clarify=dimension=>call('statsdirect_clarify_worksheet_analysis',{dimension});
       const tTest=args=>call('statsdirect_choose_worksheet_t_test',args);
       if(question===selectionRestart) { await clarify('goal'); answer='What sort of investigation are you tackling?'; }
       else if(question===selectionDesign) { await clarify('design'); answer='How were the observations collected?'; }
       else if(question===associationGoal) { await clarify('scale'); answer='Select a measurement scale for the outcome.'; }
       else if(question===pairedCategories) { await clarify('goal'); answer='The paired design and scale still apply.'; }
       else if(question===repeatedDesign) { await tTest({design:'paired'}); await clarify('design'); answer='Tell me about the repetitions or clusters.'; }
       else if(question===intervalScale) { await tTest({}); answer='A relationship between two interval variables needs a different method.'; }
       else if(confirmedDetails().includes(associationGoal)) { await clarify('goal'); answer='Could you select the investigation goal shown in the chat?'; }
       else {
         for(const dimension of ['design','goal','scale']) await clarify(dimension);
         await tTest({design:'paired'});
         answer='Please select the study design shown below.';
       }
     } else if(question==='TRE_WORKSHEET_ANALYSIS_R_EXAMPLE') {
       answer='This fictional example illustrates the method.\n```r\nt.test(c(6, 9, 12), c(5, 7, 8), paired = TRUE)\n```';
     } else if(question.startsWith('TRE_WORKSHEET_ANALYSIS_') || analysisDemo || worksheetClarification || worksheetScaleDesigns.has(question)) {
       const call=(tool,args)=>new Promise(resolve=>{
         const rid='tool-'+(++sequence);
         responses.set(rid,resolve);
         out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});
       });
       const tools=threadTools.get(p.threadId).map(t=>t.name);
       if(worksheetScaleDesigns.has(question)) {
         const design=worksheetScaleDesigns.get(question);
         const scale=await call('statsdirect_clarify_worksheet_analysis',design ? {dimension:'scale',design} : {dimension:'scale'});
         answer=JSON.stringify({scaleAccepted:scale.success});
       } else if(worksheetClarification) {
         const dimension=clarificationSteps.get(question);
         const clarify='statsdirect_clarify_worksheet_analysis';
         if(dimension) {
           const invalid=await call(clarify,{dimension:'guess'});
           const extra=await call(clarify,{dimension,workbook:'another workbook'});
           const valid=await call(clarify,{dimension});
           answer=JSON.stringify({dimension,available:tools.includes(clarify),invalid:invalid.success,extra:extra.success,
             accepted:valid.success});
         } else {
           const found=await call('statsdirect_find_worksheet_methods',{query:'Categorical Kappa'});
           const methods=found.success ? JSON.parse(found.contentItems[0].text).methods : [];
           const method=methods.find(item=>item.operation==='Kappa');
           const proposal=method ? await call('statsdirect_propose_worksheet_analysis',{methodId:method.id}) : null;
           answer=JSON.stringify({pending:proposal?.success?JSON.parse(proposal.contentItems[0].text):null});
         }
       } else {
         const help=await call('statsdirect_search_help',{query:'paired t test'});
         const scope=await call('statsdirect_workspace',{});
         const read=await call('statsdirect_read_data',{documentId:'unapproved',firstRow:2,lastRow:6,columns:[0,1]});
         const calculation=await call('statsdirect_run_analysis',{operation:'TPaired',datasetId:'unapproved'});
         const clarification=question==='TRE_WORKSHEET_ANALYSIS_RESULT_START' ? {success:false}
           : await call('statsdirect_clarify_worksheet_analysis',{dimension:'goal'});
         const mannWhitney=question==='TRE_WORKSHEET_ANALYSIS_MANN_WHITNEY';
         const operation=mannWhitney?'MannWhitney':'TPaired';
         const found=await call('statsdirect_find_worksheet_methods',{query:mannWhitney?'Mann–Whitney':'Paired t'});
         const matches=found.success ? JSON.parse(found.contentItems[0].text).methods : [];
         const methodId=matches.find(method=>method.operation===operation)?.id;
         const broad=await call('statsdirect_find_worksheet_methods',{query:'Analysis'});
         const broadMatches=broad.success?JSON.parse(broad.contentItems[0].text).methods.length:0;
         const invalid=await call('statsdirect_propose_worksheet_analysis',{methodId,columns:[0,1]});
         const unknownMethod=await call('statsdirect_propose_worksheet_analysis',{methodId:'not-a-picker-command'});
         const knownDesign=question==='TRE_WORKSHEET_ANALYSIS_PAIRED_INTERVAL' ? 'paired'
           : question==='TRE_WORKSHEET_ANALYSIS_INDEPENDENT_INTERVAL' ? 'independent' : null;
         const designTool='statsdirect_choose_worksheet_t_test';
         const invalidDesign=knownDesign && (await call(designTool,{design:'paired maybe'})).success;
         const extraDesign=knownDesign && (await call(designTool,{design:knownDesign,columns:[0,1]})).success;
         const proposal=question==='TRE_WORKSHEET_ANALYSIS_FOLLOWUP' ? null
           : knownDesign ? await call(designTool,{design:knownDesign})
           : question==='TRE_WORKSHEET_ANALYSIS_DESIGN' ? await call(designTool,{})
           : methodId ? await call('statsdirect_propose_worksheet_analysis',{methodId}) : null;
         const pending=proposal?.success?JSON.parse(proposal.contentItems[0].text):null;
         answer=analysisDemo
           ? 'A **paired t test** compares the mean difference between matched observations. Check the method and selection in the conversation, then choose **Continue to analysis**. Your worksheet and result stay on this computer.'
           : JSON.stringify({
             tools,help:help.success?help.contentItems[0].text:'',
             workspace:scope.success,read:read.success,calculation:calculation.success,invalid:invalid.success,clarification:clarification.success,
             unknownMethod:unknownMethod.success,matches,broadMatches,pending,invalidDesign,extraDesign
           });
       }
     }
     if(question==='LEARN_WORKSHEET') {
       const call=(tool,args)=>new Promise(resolve=>{const rid='tool-'+(++sequence);responses.set(rid,r=>resolve(r.success?JSON.parse(r.contentItems[0].text):{error:r.contentItems[0].text}));out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool,arguments:args}});});
       const scope=await call('statsdirect_workspace',{});
       const data=await call('statsdirect_read_data',{documentId:scope.documents[0].documentId,firstRow:2,lastRow:5,columns:[0,1]});
       answer=data.rCode?'Worksheet literal snapshot.\n```r\nstopifnot(length(.statsdirect_data[['+JSON.stringify(data.datasetId)+']][["column_0"]]) == 4)\nprint(.statsdirect_data[['+JSON.stringify(data.datasetId)+']])\n```':'MISSING_WORKSHEET_R_BINDINGS';
     }
     if(text.includes('TOOL_BOUNDARIES')){
       const call=extra=>new Promise(resolve=>{const rid='tool-'+(++sequence);responses.set(rid,resolve);out({id:rid,method:'item/tool/call',params:{threadId:p.threadId,turnId:id,callId:'call-'+sequence,tool:'statsdirect_workspace',arguments:{},...extra}});});
       const wrong=await call({threadId:'not-approved'}),namespace=await call({namespace:'unapproved'}),unknown=await call({tool:'shell'}),valid=await call({callId:'once'}),duplicate=await call({callId:'once'});
       answer=JSON.stringify({wrong:wrong.success,namespace:namespace.success,unknown:unknown.success,valid:valid.success,duplicate:duplicate.success});
     }
     out({method:'item/agentMessage/delta',params:{threadId:p.threadId,turnId:id,itemId:'reply',delta:answer}});
     out({method:'item/completed',params:{threadId:p.threadId,turnId:id,item:{type:'agentMessage',id:'reply',text:answer}}});
     out({method:'turn/completed',params:{threadId:p.threadId,turn:{id,status:'completed'}}});
   };
   if(analysisTracePath && lastQuestion.startsWith('WORKSHEET_AI_FOCUS_GATED_')) {
     const release=analysisTracePath+'.'+lastQuestion;
     function waitForRelease() {
       if(existsSync(release)) void reply();
       else turns.set(id,setTimeout(waitForRelease,30));
     }
     waitForRelease();
   } else {
     turns.set(id,setTimeout(reply,lastQuestion.includes('COPY_SELECTION_CHECK')?60000:lastQuestion.includes('SLOW_REPLY')?8000:50));
   }
   break;}
 case 'turn/interrupt':clearTimeout(turns.get(p.turnId));result({});break;
 case 'thread/unsubscribe':result({});break;
 default: if(q.id!==undefined)out({id:q.id,error:{code:-32601,message:'Unsupported mock method'}});
 }
});
