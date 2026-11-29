import test from 'node:test';
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
const require = createRequire(import.meta.url);
const {ConsoleModel} = require('../../StatsDirectUI/Assets/RConsole/console.js');

const event = (type, seq, fields = {}) => ({protocolVersion: 1, sessionId: 'retained-session', generation: 1, type, seq, ...fields});
const entered = 'x <- 42';
const script = '# authored introduction\nx <- 42\n# user-edited ending\n';
const replay = [
  event('inputEcho', 1, {origin: 'console', text: entered, prompt: '> '}),
  event('output', 2, {text: '[1] 42\n', stream: 'stdout'}),
  event('state', 3, {state: 'ready', prompt: '> '})
];
function restore(model, source = script) {
  assert.equal(model.receive(event('session', 0, {script: source, events: replay, capabilities: {consoleInput: true}})), true);
  return model;
}

test('initial native replay restores the authoritative edited script once', () => {
  const model = restore(new ConsoleModel());
  assert.equal(model.script, script);
  assert.equal(model.entries.filter(entry => entry.kind === 'input').length, 1);
  assert.equal(model.entries.find(entry => entry.kind === 'output').text, '[1] 42\n');
  assert.equal(model.state, 'ready');
});

test('repeated renderer recovery never appends replayed console commands to Script', () => {
  let model = restore(new ConsoleModel());
  for (let reload = 0; reload < 3; reload++) {
    model = restore(new ConsoleModel(), model.script);
    assert.equal(model.script, script);
    assert.deepEqual(model.history, [entered]);
  }
});

test('restored console history recalls commands while new commands append exactly once', () => {
  const model = restore(new ConsoleModel());
  assert.equal(model.navigateHistory(-1, 'unfinished draft'), entered);
  assert.equal(model.navigateHistory(1, ''), 'unfinished draft');
  const next = 'x + 1';
  assert.equal(model.receive(event('inputEcho', 4, {origin: 'console', text: next, prompt: '> '})), true);
  assert.equal(model.script, script + next + '\n');
  assert.deepEqual(model.history, [entered, next]);
  assert.equal(model.receive(event('inputEcho', 4, {origin: 'console', text: next, prompt: '> '})), false);
  assert.equal(model.script, script + next + '\n');
});

test('native command recall survives cleared output and repeated recovery without using unexecuted Script', () => {
  const batch = '# executed startup café β\nvalues <- c(\n  1, 2, 3\n)\nmean(values)';
  const recall = [batch, 'answer <- readline("Name? ")', 'sum(values)'];
  const edited = '# not executed\nneverRun <- 999\n';
  for (let reload = 0; reload < 3; reload++) {
    const model = new ConsoleModel();
    assert.equal(model.receive(event('session', 0, {
      script: edited, commandHistory: recall, events: [event('state', 8, {state: 'ready', prompt: '> '})]
    })), true);
    assert.deepEqual(model.history, recall);
    assert.deepEqual(model.entries, []);
    assert.equal(model.script, edited);
    assert.equal(model.navigateHistory(-1, 'unfinished draft'), 'sum(values)');
    assert.equal(model.navigateHistory(1, ''), 'unfinished draft');
    assert.equal(model.script, edited, 'recalling a command does not execute it or alter Script');
  }
});

test('the native recall seed is authoritative after replay and answers remain outside it', () => {
  const records = [
    event('inputEcho', 1, {origin: 'console', text: 'x <- 1'}),
    event('inputEcho', 2, {origin: 'console', text: 'x <- 2'}),
    event('inputRequested', 3, {requestId: 'q1', prompt: 'Answer? '}),
    event('inputEcho', 4, {origin: 'input', text: 'reply data', prompt: 'Answer? '}),
    event('state', 5, {state: 'ready', prompt: '> '})
  ];
  const model = new ConsoleModel();
  assert.equal(model.receive(event('session', 0, {events: records, commandHistory: ['x <- 1', 'x <- 2']})), true);
  assert.deepEqual(model.history, ['x <- 1', 'x <- 2'], 'replay does not duplicate the seeded command sequence');
  assert.equal(model.receive(event('inputEcho', 6, {origin: 'console', text: 'x + 1'})), true);
  assert.deepEqual(model.history, ['x <- 1', 'x <- 2', 'x + 1']);
  const empty = new ConsoleModel();
  empty.receive(event('session', 0, {events: records, commandHistory: []}));
  assert.deepEqual(empty.history, [], 'an explicit empty seed replaces replay-derived recall');
});

test('recall seeds retain multiline commands within the existing limits and ignore noncommands', () => {
  const model = new ConsoleModel();
  const commands = Array.from({length: 105}, (_, index) => `value <- ${index}`);
  model.receive(event('session', 0, {commandHistory: [null, 42, {}, '', '   ', ...commands]}));
  assert.deepEqual(model.history, commands.slice(-100));
  const large = '# startup\n' + 'x'.repeat(500001);
  const batch = new ConsoleModel();
  batch.receive(event('session', 0, {commandHistory: ['old command', large]}));
  assert.deepEqual(batch.history, [large], 'a large submitted batch remains intact as the newest entry');
  const oldHost = restore(new ConsoleModel());
  assert.deepEqual(oldHost.history, [entered], 'older hosts without a seed still recover recall from echoes');
});

test('optional file notice metadata survives live output and renderer recovery', () => {
  const model = restore(new ConsoleModel());
  const filePath = 'C:\\R output\\résumé #1.txt', label = 'résumé #1.txt';
  const file = event('notice', 4, {text: 'File written: ' + label, filePath, label});
  assert.equal(model.receive(file), true);
  const notice = model.entries.at(-1);
  assert.deepEqual(notice, {kind: 'notice', text: 'File written: ' + label, filePath, label});
  assert.equal(model.script, script);
  const recovered = new ConsoleModel();
  assert.equal(recovered.receive(event('session', 0, {script, events: [...replay, file]})), true);
  assert.deepEqual(recovered.entries.at(-1), notice);
  assert.equal(recovered.script, script);
  assert.equal(recovered.receive(event('notice', 5, {text: 'Plain notice remains supported'})), true);
  assert.equal(recovered.entries.at(-1).text, 'Plain notice remains supported');
  assert.equal(recovered.entries.at(-1).filePath, undefined);
});

test('host-reported output omission survives renderer recovery and resets with a new session', () => {
  const model = new ConsoleModel();
  model.receive(event('session', 0));
  model.receive(event('output', 3, {stream: 'stderr', text: 'Newest line\n', outputOmitted: true}));
  assert.equal(model.snapshot().trimmed, true);
  assert.deepEqual(model.snapshot().transcript, [{kind: 'output', stream: 'stderr', text: 'Newest line\n', hasPreview: false}]);

  const recovered = new ConsoleModel();
  recovered.receive(event('session', 0, {outputOmitted: true, events: replay}));
  assert.equal(recovered.snapshot().trimmed, true);
  assert.equal(recovered.snapshot().state, 'ready');
  recovered.receive(event('session', 0, {generation: 2, sessionId: 'next'}));
  assert.equal(recovered.snapshot().trimmed, false);
  assert.deepEqual(recovered.snapshot().transcript, []);
});

test('a new command keeps the tail of an output entry that filled the console', () => {
  const textBudget = 64;
  const model = new ConsoleModel({textBudget});
  const lastLine = 'LAST LINE 1\n';
  const output = 'x'.repeat(textBudget - lastLine.length) + lastLine;
  const next = 'cat(42)', nextOutput = '42\n';
  model.receive(event('session', 0));
  model.receive(event('output', 1, {stream: 'stdout', text: output}));
  assert.equal(model.snapshot().outputText, output);

  model.receive(event('inputEcho', 2, {origin: 'console', text: next, prompt: '> '}));
  model.receive(event('output', 3, {stream: 'stdout', text: nextOutput}));
  const retained = model.snapshot();
  const retainedTail = output.slice(next.length + nextOutput.length);
  assert.equal(retained.transcript[0].text, retainedTail);
  assert.equal(retained.transcript[0].stream, 'stdout');
  assert.equal(retained.outputText, `${retainedTail}\n> ${next}\n${nextOutput}`);
  assert.equal(retained.trimmed, true);
});

test('retaining an output tail keeps a pending question and does not split a character', () => {
  const model = new ConsoleModel({textBudget: 6});
  model.receive(event('session', 0));
  model.receive(event('output', 1, {stream: 'stdout', text: 'ab\u{1f642}cd'}));
  model.receive(event('inputRequested', 2, {requestId: 'q1', prompt: 'Q? '}));
  assert.equal(model.snapshot().outputText, 'cd\nQ? ');
  assert.equal(model.snapshot().requestId, 'q1');
  assert.equal(model.snapshot().trimmed, true);
});


test('executed startup batches enter recall intact without duplicating Script or executing recalled code', () => {
  const source = '# Startup example\nvalues <- c(\n  1, 2, 3\n)\nmean(values)\n';
  const model = new ConsoleModel();
  assert.equal(model.receive(event('session', 0, {script: source})), true);
  assert.deepEqual(model.history, [], 'opening source without running it does not create executed history');
  const submitted = event('inputEcho', 1, {origin: 'script', text: source, prompt: '> '});
  assert.equal(model.receive(submitted), true);
  assert.equal(model.script, source);
  assert.deepEqual(model.history, [source]);
  assert.equal(model.navigateHistory(-1, 'unfinished <- 7'), source);
  assert.equal(model.navigateHistory(1, ''), 'unfinished <- 7');
  assert.equal(model.script, source, 'recall is an edit, not a new execution or Script append');
  assert.equal(model.receive(submitted), false, 'repeated event is not another history entry');
  const recovered = new ConsoleModel();
  assert.equal(recovered.receive(event('session', 0, {script: source, events: [submitted]})), true);
  assert.deepEqual(recovered.history, [source]);
  assert.equal(recovered.script, source);
});

test('renderer recovery retains unanswered questions after Stop or error without inventing replies or code', () => {
  for (const status of ['interrupted','error']) {
    const events = [
      event('inputEcho',1,{origin:'script',commandId:'cmd-question',text:'answer <- readline(prompt)',prompt:'> '}),
      event('inputRequested',2,{requestId:'question-1',commandId:'cmd-question',prompt:'Which method? '}),
      event('commandFinished',3,{status}),
      event('state',4,{state:'ready',prompt:'> '})
    ];
    const authored = '# unexecuted edits\nanswer <- readline(prompt)\n';
    for (let reload=0;reload<3;reload++) {
      const model = new ConsoleModel();
      assert.equal(model.receive(event('session',0,{script:authored,events})),true);
      const questions=model.entries.filter(entry=>entry.kind==='question');
      assert.equal(questions.length,1); assert.equal(questions[0].text,'Which method? ');
      assert.equal(questions[0].commandId,'cmd-question'); assert.equal(questions[0].answered,false);
      assert.equal(model.entries.some(entry=>entry.origin==='input'),false);
      assert.equal(model.script,authored); assert.deepEqual(model.history,['answer <- readline(prompt)']);
    }
  }
});

test('a pending question recovers its reply target and an answered question replays once', () => {
  const authored = '# source stays exactly edited\n';
  const question = event('inputRequested',1,{requestId:'question-1',commandId:'cmd-question',prompt:'Answer? '});
  const model=new ConsoleModel();
  assert.equal(model.receive(event('session',0,{script:authored,events:[question]})),true);
  assert.deepEqual(model.submission(''),{protocolVersion:1,action:'inputReply',sessionId:'retained-session',generation:1,requestId:'question-1',text:''});
  const reply=event('inputEcho',2,{origin:'input',requestId:'question-1',prompt:'Answer? ',text:'answer data'});
  const events=[question,reply,event('state',3,{state:'ready',prompt:'> '})];
  for(let reload=0;reload<3;reload++) {
    const restored=new ConsoleModel();
    assert.equal(restored.receive(event('session',0,{script:authored,events})),true);
    assert.equal(restored.snapshot().outputText,'Answer? \nanswer data');
    assert.equal(restored.entries.filter(entry=>entry.kind==='question').length,1);
    assert.equal(restored.entries[0].answered,true);
    assert.equal(restored.script,authored);assert.deepEqual(restored.history,[]);
  }
});

test('report export keeps the selected command, its charts and its own omission state', () => {
  const model = new ConsoleModel({textBudget: 36});
  const send = (seq, type, data = {}) => model.receive({protocolVersion: 1, sessionId: 'report',
    generation: 1, seq, type, ...data});
  const preview = 'data:image/svg+xml;base64,PHN2Zy8+';
  send(0, 'session');
  send(1, 'output', {stream: 'stdout', commandId: 2, text: 'X'.repeat(32)});
  send(2, 'plot', {commandId: 2, plotId: 'first', revision: 1, preview});
  send(3, 'plot', {commandId: 5, plotId: 'second', revision: 1, label: 'Follow-up chart', preview});
  send(4, 'output', {stream: 'stdout', commandId: 5, text: 'Newest output'});
  assert.deepEqual(model.reportState().commandIds, [2, 5]);
  assert.deepEqual(model.reportOutput(2).entries.map(entry => entry.text ?? entry.plotId),
    ['X'.repeat(36 - 'Newest output'.length), 'first']);
  assert.deepEqual(model.reportOutput(5).entries.map(entry => entry.text ?? entry.plotId),
    ['second', 'Newest output']);
  assert.equal(model.reportOutput(5).entries[0].label, 'Follow-up chart');
  assert.equal(model.reportOutput(2).omitted, true);
  assert.equal(model.reportOutput(5).omitted, false);
  model.clearOutput(5);
  assert.deepEqual(model.reportState().commandIds, []);
  assert.equal(model.reportOutput(2).omitted, false);
  assert.equal(model.reportOutput(5).omitted, true);
  send(5, 'output', {stream: 'stdout', commandId: 5, text: 'Remaining output'});
  send(6, 'output', {stream: 'stdout', commandId: 8, text: 'Different command'});
  assert.deepEqual(model.reportOutput(5).entries.map(entry => entry.text), ['Remaining output']);
  assert.deepEqual(model.reportOutput(8).entries.map(entry => entry.text), ['Different command']);
});

test('an unavailable chart and parts lost from native replay mark only their own runs', () => {
  const model = new ConsoleModel();
  const event = (seq, type, data = {}) => ({protocolVersion: 1, sessionId: 'replayed-report',
    generation: 4, seq, type, ...data});
  model.receive(event(0, 'session', {omittedReportRuns: [2], events: [
    event(1, 'output', {commandId: 2, text: 'older tail'}),
    event(2, 'output', {commandId: 4, text: 'text beside missing preview'}),
    event(3, 'plot', {commandId: 4, plotId: 'unavailable', revision: 1}),
    event(4, 'output', {commandId: 6, text: 'complete'})
  ]}));
  assert.deepEqual(model.reportState().commandIds, [2, 4, 6]);
  assert.equal(model.reportOutput(2).omitted, true);
  assert.equal(model.reportOutput(4).omitted, true);
  assert.equal(model.reportOutput(4).entries.length, 1);
  assert.equal(model.reportOutput(6).omitted, false);
  model.receive({...event(0, 'session'), generation: 5});
  assert.deepEqual(model.reportState().commandIds, []);
  assert.equal(model.reportOutput(2).omitted, false);
});
