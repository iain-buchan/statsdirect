import {richText} from './Shared/Learning/rich-text.mjs';
import {pairedDifferencePlot} from './paired-difference-plot.mjs';
// The Script AI conversation page.  The program posts the whole conversation after every change: the messages so far and the reply
// being streamed.  Each message is rendered from its Markdown once; only the streamed reply is rendered again as it grows, and the
// view follows each new question and its reply, staying put if the reader scrolls back or selects text. Everything in a
// message is text to be escaped: Markdown is read into a small set of elements, and no markup in a reply reaches the page as markup.
// Worksheet controls come separately from the native host and never from the reply's Markdown.
(() => {
  const container = document.getElementById('conversation');
  const post = message => { try { window.chrome.webview.postMessage(message); } catch (error) { } };
  // Only the renderer's own code buttons, each beside the code its block shows, are relabelled, bound and counted; any other
  // element with data-code is left alone (learning-v1.1.14, HOST-CONTRACT.md, Code blocks).
  const shownCode = button => button.closest('.code-block')?.querySelector('pre>code')?.textContent;
  const codeAction = kind => `.code-block>.code-actions>button[data-code${kind ? `="${kind}"` : ''}]`;
  const codeButtons = (element, selector) => [...element.querySelectorAll(selector)].filter(button => typeof shownCode(button) === 'string');
  const rBlockActions = `${codeAction('open')}, ${codeAction('run')}`;
  // The actions on all of a reply's R code, which come after its blocks in the reply's Suggested R code section.
  const allActions = '.r-code-disclosure>.r-code-all>button[data-code]';
  // Same offline, sanitized Markdown/TeX renderer as Learning and the Mac AI pane.
  // A folded reply (the worksheet, script and report assistants) shows its explanation first and then one closed "Suggested R code" section
  // that holds every R block of the reply, in the reply's order, with all the R actions: Copy and Open in R on each block,
  // or, where the code runs in the script window's own R session, Copy and Run in this R session on a single block and
  // Copy and Run this block on each of several.  Several blocks are numbered: R block 1, R block 2.  The script and report
  // assistants add, after several blocks, Copy all R code and Run all blocks, or Open all in R where the code does not run in an R session.  Code in
  // other languages stays where the reply has it.  StatsDirect for Mac lays the section out in the same way.
  function render(text, foldRCode) {
    const body = document.createElement('div');
    body.className = 'body';
    body.innerHTML = richText(text);
    const rButtons = codeButtons(body, codeAction('r'));
    const several = foldRCode && rButtons.length > 1;
    for (const button of rButtons) {
      button.dataset.code = runInCurrentR ? 'run' : 'open';
      if (runInCurrentR) button.textContent = several ? 'Run this block' : 'Run in this R session';
    }
    if (foldRCode && rButtons.length) {
      const details = document.createElement('details');
      details.className = 'r-code-disclosure';
      const summary = document.createElement('summary');
      summary.textContent = 'Suggested R code';
      details.append(summary);
      rButtons.forEach((button, index) => {
        const block = button.closest('.code-block');
        if (several) {
          const name = `R block ${index + 1}`;
          const caption = block.querySelector('.code-actions>span');
          if (caption) caption.textContent = name;
          block.setAttribute('role', 'group');
          block.setAttribute('aria-label', name);
        }
        details.append(block);
      });
      if (several && allRCodeActions) {
        const all = document.createElement('div');
        all.className = 'r-code-all';
        const add = (label, what) => {
          const button = document.createElement('button');
          button.type = 'button'; button.dataset.code = what; button.textContent = label;
          all.append(button);
        };
        add('Copy all R code', 'copy-all');
        if (runInCurrentR) add('Run all blocks', 'run-all'); else add('Open all in R', 'open-all');
        details.append(all);
      }
      body.append(details);
    }
    return body;
  }

  // The page's state: the messages rendered, in order, and the streamed reply.
  const rendered = [];
  // A message's place in the conversation as the program has it. The line where the account changed is not a message.
  const placeOf = element => rendered.findIndex(row => row.element === element);
  let welcomeElement = null, earlierElement = null;
  let worksheetActionElement = null, worksheetActionKey = '';
  let partialElement = null, partialText = '', renders = 0, applied = 0, context = 0, requests = 0, copying = null, collapseRCode = false, runInCurrentR = false, allRCodeActions = false;
  let followedTop = null;
  function bind(element) {
    element.querySelectorAll('a').forEach(a=>{if(!/^https?:\/\//i.test(a.getAttribute('href')??''))a.removeAttribute('href');else {a.target='_blank';a.rel='noopener noreferrer';}});
    codeButtons(element, codeAction()).forEach(button => button.onclick = () => {
      const code = shownCode(button);
      if (typeof code !== 'string') return;
      // Copy is confirmed by the program: the button says "Copied" only when the program answers that it has copied the block.
      const request = ++requests;
      if (button.dataset.code === 'copy') copying = { request, button };
      // Open in R and Run also send the code this page shows in each of the message's R blocks before the clicked one, so that
      // the program uses its own block only where its reading of the reply has that same R code up to the block
      // (learning-v1.1.13, HOST-CONTRACT.md, Code blocks).
      const rButtons = codeButtons(element, rBlockActions), blockIndex = rButtons.indexOf(button);
      post({ action: 'code', what: button.dataset.code, code, context, request,
        messageIndex: placeOf(element), blockIndex,
        before: rButtons.slice(0, Math.max(blockIndex, 0)).map(shownCode) });
    });
    // Copy all R code, Run all blocks and Open all in R send the code this page shows in every R block of the reply, in order.
    // The program copies, runs or opens its own blocks only where its reading of the saved reply has exactly those blocks.
    element.querySelectorAll(allActions).forEach(button => button.onclick = () => {
      const all = { 'copy-all': 'copyAll', 'run-all': 'runAll', 'open-all': 'openAll' }[button.dataset.code];
      if (!all) return;
      const request = ++requests;
      if (all === 'copyAll') copying = { request, button };
      post({ action: 'code', what: all, context, request, messageIndex: placeOf(element),
        codes: codeButtons(element, rBlockActions).map(shownCode) });
    });
    element.querySelectorAll('a').forEach(a => { if (!/^https?:\/\//i.test(a.getAttribute('href') || '')) a.removeAttribute('href'); });
  }
  // The streamed reply's block, rendered again as it grows: only the children that changed are replaced, so that the paragraphs
  // before the one being written, and any selection in them, stay as they are.
  function renderInto(element, text) {
    const body = element.querySelector('.body'), fresh = render(text, collapseRCode);
    // Keep the reader's disclosure state when a reply grows or finishes.
    if (collapseRCode) {
      fresh.querySelectorAll('[data-code]').forEach(button => button.disabled = true);
      const previous = body.querySelectorAll('.r-code-disclosure');
      fresh.querySelectorAll('.r-code-disclosure').forEach((details, index) => {
        details.open = previous[index]?.open ?? false;
      });
    }
    const old = [...body.childNodes], now = [...fresh.childNodes];
    let same = 0;
    while (same < old.length && same < now.length && old[same].isEqualNode(now[same])) same++;
    for (let k = old.length - 1; k >= same; k--) old[k].remove();
    for (let k = same; k < now.length; k++) body.appendChild(now[k]);
    bind(element); renders++;
  }
  function appendWorksheetReads(element, reads) {
    if (!Array.isArray(reads) || reads.length === 0) return;
    const details = document.createElement('details');
    details.className = 'worksheet-evidence';
    const summary = document.createElement('summary');
    summary.textContent = 'Data used';
    const list = document.createElement('ul');
    for (const read of reads) {
      const item = document.createElement('li');
      item.textContent = [read.workbook, read.sheet, read.ranges.join(', ')].join(' · ');
      if (read.partial) item.append(' (part of the worksheet’s used range)');
      list.append(item);
    }
    details.append(summary, list);
    element.append(details);
  }
  function block(role, text) {
    const element = document.createElement('section');
    element.className = 'message ' + (role === 'user' ? 'user' : 'assistant');
    const who = document.createElement('div');
    who.className = 'who';
    who.textContent = role === 'user' ? 'You' : 'StatsDirect AI';
    element.append(who, render(text, collapseRCode && role === 'assistant'));
    bind(element); renders++;
    return element;
  }
  const scroller = () => document.scrollingElement || document.documentElement;
  const atEnd = () => { const d = scroller(); return d.scrollTop + d.clientHeight >= d.scrollHeight - 4; };
  // While the view follows a reply, the browser leaves it where it is. A notice that narrows the conversation wraps its lines
  // again, and scroll anchoring would then move the view as though the reader had scrolled away. A reader who does move away
  // has the anchoring back, so that the lines being read keep their place.
  const followed = top => { followedTop = top; document.documentElement.style.overflowAnchor = document.body.style.overflowAnchor = top === null ? '' : 'none'; };
  addEventListener('scroll', () => { if (followedTop !== null && Math.abs(scroller().scrollTop - followedTop) >= 1 && !atEnd()) followed(null); }, { passive: true });

  // Where another account took over: the messages above the line stay on this computer. The program words it from the account
  // connected now. It is not saved with the conversation.
  function updateEarlier(earlier) {
    const count = Number.isInteger(earlier?.count) && earlier.count <= rendered.length ? earlier.count : 0;
    if (count < 1) { earlierElement?.remove(); earlierElement = null; return; }
    if (!earlierElement) {
      earlierElement = document.createElement('p');
      earlierElement.className = 'earlier-messages';
    }
    const text = String(earlier.text ?? '');
    if (earlierElement.textContent !== text) earlierElement.textContent = text;
    const next = rendered[count]?.element ?? partialElement ?? worksheetActionElement;
    if (!earlierElement.isConnected || earlierElement.nextElementSibling !== next) container.insertBefore(earlierElement, next);
  }

  function updateWorksheetAction(action) {
    const available = typeof action?.token === 'string' && ['empty', 'compare', 'choose', 'paired-interval', 'independent-interval', 'clarify', 'confirm'].includes(action.kind);
    const key = available ? JSON.stringify(action) : '';
    if (key === worksheetActionKey) return;
    const transferFocus = worksheetActionElement?.contains(document.activeElement);
    const focusedChoice = transferFocus ? document.activeElement.dataset.choice : null;
    worksheetActionElement?.remove();
    worksheetActionElement = null;
    worksheetActionKey = key;
    if (!available) return;

    const section = document.createElement('section');
    section.className = 'message assistant worksheet-analysis';
    section.dataset.worksheetAction = action.kind;
    section.dataset.token = action.token;
    section.setAttribute('aria-label', action.kind === 'confirm' ? 'Proposed worksheet method'
      : action.kind === 'empty' ? 'Getting started with a workbook'
      : action.kind === 'choose' ? 'Study design'
      : action.kind === 'paired-interval' ? 'Paired interval measurements'
      : action.kind === 'independent-interval' ? 'Independent interval measurements'
      : action.kind === 'clarify' ? 'Analysis question' : 'Choose a worksheet method');
    const actions = document.createElement('div');
    actions.className = 'worksheet-analysis-actions';
    const requestContext = context;
    function button(label, choice) {
      const option = document.createElement('button');
      option.type = 'button';
      const suggested = choice === action.suggestedBranch;
      option.textContent = suggested ? 'Suggested · ' + label : label;
      if (suggested) option.dataset.recommended = 'true';
      option.dataset.action = 'worksheet-analysis';
      option.dataset.choice = choice;
      option.addEventListener('click', () => post({ action: 'worksheetAnalysis', token: action.token, choice, context: requestContext }));
      actions.append(option);
      return option;
    }
    function paragraph(text) {
      const p = document.createElement('p');
      p.textContent = text;
      section.append(p);
      return p;
    }
    if (action.kind === 'empty') {
      button('Open example workbook', 'example');
      button('Workbook help', 'help');
    } else if (action.kind === 'compare') {
      button('Help me choose a method', 'guide');
      button('Browse methods', 'browse');
    } else if (action.kind === 'choose') {
      const question = document.createElement('p');
      question.textContent = 'Were these measurements taken from the same people or units?';
      section.append(question);
      button('Same people or units', 'paired');
      button('Separate groups', 'independent');
    } else if (action.kind === 'paired-interval' || action.kind === 'independent-interval') {
      const paired = action.kind === 'paired-interval';
      const {sizeKnown, diagnostics = [], largeSample, pairingQuestion} = action;
      for (const line of diagnostics) paragraph(line);
      if (!sizeKnown && !diagnostics.length)
        paragraph(paired ? 'How many complete pairs are there?' : 'How many observations are there in each group?');
      const showFeedback = () => {
        if (!action.feedback) return;
        const feedback = paragraph(action.feedback);
        feedback.className = 'worksheet-analysis-feedback';
        feedback.setAttribute('role', 'status');
      };
      if (pairingQuestion) {
        // Two columns of the same size may be paired: the design is settled before the distribution question.
        paragraph(pairingQuestion).className = 'worksheet-analysis-pairing';
        showFeedback();
        button('Yes, independent groups', 'check');
        button('No, they are paired', 'paired');
      } else {
        if (action.recommendation) {
          const explanation = paragraph(action.recommendation);
          explanation.className = 'worksheet-analysis-recommendation';
          const heading = document.createElement('strong');
          heading.textContent = action.suggestedBranch ? 'Suggested branch' : 'Review the differences';
          explanation.prepend(heading, document.createElement('br'));
        } else {
          // The verdict of the Shapiro–Wilk results comes before the question it helps to answer.
          if (action.normality) paragraph(action.normality);
          // The Help's own prompt for its three choices.
          paragraph('Select one:');
        }
        // The user is told to look at plots as well. Without counts there is no result to add to.
        if (paired && action.canPlot) {
          const toggle = button(action.plot ? 'Hide paired differences' : 'Plot paired differences', 'plot');
          toggle.setAttribute('aria-expanded', String(!!action.plot));
          if (action.plot) section.append(pairedDifferencePlot(action.plot));
        } else if (!paired || !diagnostics.length) {
          paragraph(action.plotAdvice || 'Look at plots of the data before you choose.');
        }
        showFeedback();
        if (action.canCheck) button(paired ? 'Check selected pairs' : 'Check two sample columns', 'check');
        // The Help's three choices, in its words; only those that fit the counts shown are offered. Without counts all are.
        if (largeSample !== false) button('Large sample (n > 100)', 'large');
        if (largeSample !== true) {
          button('Small to medium sample from a normal distribution', 'normal');
          button('Small to medium sample from a non-normal distribution', 'non-normal');
        } else {
          // Above 100 the rank methods stay available (Wilcoxon signed ranks for pairs), without the small-sample wording.
          button(paired ? 'Non-normal differences' : 'Non-normal distributions within groups', 'non-normal');
        }
        button('Change design', 'back');
      }
    } else if (action.kind === 'clarify') {
      const question = document.createElement('p');
      question.textContent = action.question;
      section.append(question);
      // The Help's definition or example sits under each answer that has one.
      const explained = action.options.some(option => option.hint);
      if (explained) actions.classList.add('worksheet-analysis-explained');
      for (const option of action.options) {
        button(option.label, option.id);
        if (!explained) continue;
        const hint = document.createElement('span');
        hint.className = 'worksheet-analysis-hint';
        hint.textContent = option.hint || '';
        actions.append(hint);
      }
    } else {
      const heading = document.createElement('h2');
      heading.textContent = String(action.method ?? '');
      section.append(heading);
      const details = document.createElement('dl');
      const sheet = [action.workbook, action.sheet].filter(Boolean).join(' · ');
      for (const [label, value] of [
        ['Menu', action.menuPath],
        ['Worksheet', sheet],
        ['Selection', action.selection],
        ['Expected inputs', action.inputs],
        ['Results', action.destination]
      ]) {
        if (!value) continue;
        const term = document.createElement('dt'), description = document.createElement('dd');
        term.textContent = label;
        description.textContent = String(value);
        details.append(term, description);
      }
      section.append(details);
      if (action.effect) {
        const effect = document.createElement('p');
        effect.className = 'worksheet-analysis-effect';
        effect.textContent = String(action.effect);
        section.append(effect);
      }
      for (const line of action.diagnostics ?? []) paragraph(line);
      if (action.intervalAdvice) paragraph(action.intervalAdvice);
      button('Continue to analysis', 'continue');
      if (action.intervalAdvice) button('Change sample choice', 'sample');
      else if (action.choice === 'paired' || action.choice === 'independent') button('Change design', 'change');
    }
    section.append(actions);
    container.append(section);
    worksheetActionElement = section;
    if (transferFocus) {
      const target = [...actions.querySelectorAll('button')].find(option => option.dataset.choice === focusedChoice);
      (target ?? actions.querySelector('button'))?.focus({ preventScroll: true });
    }
  }

  // A streamed paragraph can be replaced when its Markdown changes. Bookmark the
  // selection within each message body so removing those nodes does not remove
  // the reader's selection. Keep anchor/focus separately for backwards selections.
  function saveSelection() {
    const selection = getSelection();
    if (!selection || selection.isCollapsed || !container.contains(selection.anchorNode) || !container.contains(selection.focusNode)) return null;
    const point = (node, offset) => {
      const element = node.nodeType === Node.ELEMENT_NODE ? node : node.parentElement;
      const body = element.closest('.body') || container;
      const range = document.createRange(); range.selectNodeContents(body); range.setEnd(node, offset);
      return { node, offset, body, index: [...container.children].indexOf(body.closest('.message')), textOffset: range.toString().length };
    };
    return { anchor: point(selection.anchorNode, selection.anchorOffset), focus: point(selection.focusNode, selection.focusOffset) };
  }
  function restoreSelection(bookmark) {
    if (!bookmark) return;
    const point = saved => {
      if (container.contains(saved.node)) return [saved.node, Math.min(saved.offset, saved.node.nodeType === Node.TEXT_NODE ? saved.node.length : saved.node.childNodes.length)];
      const body = saved.body.isConnected ? saved.body : container.children[saved.index]?.querySelector('.body');
      if (!body) return null;
      const walker = document.createTreeWalker(body, NodeFilter.SHOW_TEXT);
      let node, previous, remaining = saved.textOffset;
      while ((node = walker.nextNode())) {
        if (remaining <= node.length) return [node, remaining];
        remaining -= node.length; previous = node;
      }
      return previous ? [previous, previous.length] : [body, 0];
    };
    const anchor = point(bookmark.anchor), focus = point(bookmark.focus);
    if (anchor && focus) getSelection().setBaseAndExtent(anchor[0], anchor[1], focus[0], focus[1]);
  }

  function update(m) {
    context = m.context;
    const reset = m.reset || collapseRCode !== Boolean(m.collapseRCode) || runInCurrentR !== Boolean(m.runInCurrentR)
      || allRCodeActions !== Boolean(m.allRCodeActions);
    collapseRCode = Boolean(m.collapseRCode);
    runInCurrentR = Boolean(m.runInCurrentR);
    allRCodeActions = Boolean(m.allRCodeActions);
    const selection = reset ? null : saveSelection();
    const scroll = scroller();
    const top = scroll.scrollTop;
    const messages = Array.isArray(m.messages) ? m.messages : [];
    const submitted = messages.slice(rendered.length).some(message => message.role === 'user');
    // The native status line can shorten the viewport without the reader having scrolled away.
    const stayedAtLastPosition = followedTop !== null && Math.abs(top - followedTop) < 1;
    const follow = reset || submitted || (!selection && (atEnd() || stayedAtLastPosition));
    if (reset) {
      container.replaceChildren(); rendered.length = 0; partialElement = null; partialText = ''; welcomeElement = null;
      worksheetActionElement = null; worksheetActionKey = ''; earlierElement = null;
    }
    const partial = String(m.partial ?? '');
    if (!messages.length && !partial && m.welcome) {
      if (welcomeElement?.dataset.welcome !== m.welcome) {
        welcomeElement?.remove();
        welcomeElement = block('assistant', m.welcome);
        welcomeElement.classList.add('welcome');
        welcomeElement.dataset.welcome = m.welcome;
        container.insertBefore(welcomeElement, worksheetActionElement);
      }
    } else if (welcomeElement) {
      welcomeElement.remove();
      welcomeElement = null;
    }
    let same = 0;
    while (same < rendered.length && same < messages.length && rendered[same].role === messages[same].role && rendered[same].text === messages[same].text && rendered[same].model === messages[same].model) same++;
    for (let j = rendered.length - 1; j >= same; j--) { rendered[j].element.remove(); rendered.pop(); }
    for (let j = same; j < messages.length; j++) {
      const role = messages[j].role === 'user' ? 'user' : 'assistant', text = String(messages[j].text ?? '');
      let element;
      if (j === messages.length - 1 && partialElement && role === 'assistant' && (text === partialText || collapseRCode) && !m.partial) {
        // Keep the streamed block on completion, including any open R disclosures.
        element = partialElement;
        if (text !== partialText) renderInto(element, text);
        element.classList.remove('partial'); partialElement = null; partialText = '';
      }
      else { element = block(role, text); container.insertBefore(element, partialElement ?? worksheetActionElement); }
      if (role === 'assistant') {
        // This may be the same DOM node as the partial reply. The model comes from the host, never from Markdown.
        element.querySelector('.who').textContent = 'StatsDirect AI' + (messages[j].model ? ' · ' + messages[j].model : '');
        const disclosure = element.querySelector('.r-code-disclosure');
        if (disclosure && messages[j].worksheetRowNotice) {
          const notice = document.createElement('div');
          notice.className = 'worksheet-row-notice';
          notice.textContent = messages[j].worksheetRowNotice;
          disclosure.before(notice);
        }
        appendWorksheetReads(element, messages[j].worksheetReads);
        const choice = messages[j].worksheetDecision;
        if (choice) {
          const record = document.createElement('div');
          record.className = 'worksheet-decision';
          const method = document.createElement('strong');
          method.textContent = choice.method;
          const selection = document.createElement('div');
          selection.textContent = 'Selection at Continue · ' + choice.selection;
          record.append(method, selection);
          if (choice.reason) {
            const reason = document.createElement('p');
            reason.textContent = choice.reason;
            record.append(reason);
          }
          element.append(record);
        }
      }
      rendered.push({ role, text, model: messages[j].model, element, incomplete: role === 'assistant' && messages[j].incomplete === true });
    }
    if (partial !== partialText) {
      if (!partial) { if (partialElement) partialElement.remove(); partialElement = null; }
      else if (partialElement) renderInto(partialElement, partial);
      else { partialElement = block('assistant', partial); partialElement.classList.add('partial'); container.insertBefore(partialElement, worksheetActionElement); }
      partialText = partial;
    }
    if (partialElement) partialElement.querySelectorAll('[data-code]').forEach(button=>button.disabled=true);
    // A reply that was stopped before it was complete keeps Copy, and Open in R for review, on its code. Its code is not run
    // from here: Run in this R session, Run this block and Run all blocks stay disabled.
    for (const row of rendered) row.element.querySelectorAll('[data-code]').forEach(button => {
      button.disabled = row.incomplete && (button.dataset.code === 'run' || button.dataset.code === 'run-all');
    });
    updateWorksheetAction(m.worksheetAction);
    updateEarlier(m.earlier);
    restoreSelection(selection);
    scroll.scrollTop = follow ? scroll.scrollHeight : top;
    followed(follow ? scroll.scrollTop : null);
    if (typeof m.sequence === 'number') applied = m.sequence;
  }

  // For the program and its checks.
  const textNodes = () => { const walker = document.createTreeWalker(container, NodeFilter.SHOW_TEXT); const nodes = []; let n; while ((n = walker.nextNode())) nodes.push(n); return nodes; };
  window.conversation = {
    state: () => { const d = scroller(); return { count: rendered.length, partial: partialText.length, renders, applied, atEnd: atEnd(), scrollTop: d.scrollTop, scrollHeight: d.scrollHeight, clientHeight: d.clientHeight, text: container.innerText }; },
    select: text => { for (const node of textNodes()) { const at = node.data.indexOf(text); if (at >= 0) { const range = document.createRange(); range.setStart(node, at); range.setEnd(node, at + text.length); const s = getSelection(); s.removeAllRanges(); s.addRange(range); return true; } } return false; },
    selection: () => getSelection().toString(),
    scrollToText: text => { for (const node of textNodes()) if (node.data.includes(text)) { node.parentElement.scrollIntoView({ block: 'start' }); return true; } return false; },
    scrollToEnd: () => { scroller().scrollTop = scroller().scrollHeight; return atEnd(); },
    scrollTo: top => { scroller().scrollTop = top; return scroller().scrollTop; },
    update
  };
  function copied(m) {
    if (!copying || copying.request !== m.request) return;
    const button = copying.button; copying = null;
    const label = button.dataset.code === 'copy-all' ? 'Copy all R code' : 'Copy';
    button.textContent = 'Copied'; setTimeout(() => { button.textContent = label; }, 1500);
  }
  window.chrome?.webview?.addEventListener('message', e => { if (e.data && e.data.action === 'update') update(e.data); else if (e.data && e.data.action === 'copied') copied(e.data); });
  post({ action: 'ready' });
})();
