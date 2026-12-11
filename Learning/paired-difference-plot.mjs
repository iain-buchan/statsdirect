// The paired card receives either complete first-minus-second differences or counts in equal-width bins.
export function pairedDifferencePlot(plot) {
  const figure = document.createElement('figure');
  figure.className = 'paired-difference-plot';
  const caption = document.createElement('figcaption');
  caption.textContent = `${plot.first} − ${plot.second} · ${plot.count} complete ${plot.count === 1 ? 'pair' : 'pairs'}`;
  figure.append(caption);

  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('role', 'img');
  const add = (tag, attributes, text) => {
    const el = document.createElementNS(svg.namespaceURI, tag);
    for (const [key, value] of Object.entries(attributes)) el.setAttribute(key, String(value));
    if (text != null) el.textContent = text;
    svg.append(el);
    return el;
  };
  const { min, max } = plot;
  const left = 18, right = 282, width = right - left;
  const position = value => {
    if (min === max) return (left + right) / 2;
    const span = max - min;
    const fraction = Number.isFinite(span) ? (value - min) / span : (value / 2 - min / 2) / (max / 2 - min / 2);
    return left + fraction * width;
  };
  function compact(value) {
    const magnitude = Math.abs(value);
    const scientific = magnitude >= 1e7 || (magnitude > 0 && magnitude < .0001);
    return value.toLocaleString(undefined, { maximumSignificantDigits: 6, notation: scientific ? 'scientific' : 'standard' });
  }
  const format = min !== max && compact(min) === compact(max) ? String : compact;
  let baseline;
  let description;
  if (plot.values) {
    // Keep each x coordinate exact. Lift overlapping points, including ties, into the next free lane.
    const sorted = [...plot.values].sort((a, b) => a - b);
    const lastX = [];
    const dots = sorted.map(value => {
      const x = position(value);
      let lane = lastX.findIndex(previous => x - previous >= 7);
      if (lane < 0) lane = lastX.length;
      lastX[lane] = x;
      return { x, lane, value };
    });
    baseline = Math.max(32, 12 + 7 * lastX.length);
    for (const { x, lane, value } of dots)
      add('circle', { cx: x, cy: baseline - 4 - 7 * lane, r: 2.9, 'data-value': value });
    description = 'Paired differences, in ascending order: ' + sorted.map(format).join(', ') + '.';
  } else {
    baseline = 86;
    const highest = Math.max(...plot.bins);
    const binWidth = width / plot.bins.length;
    plot.bins.forEach((count, index) => {
      if (!count) return;
      const height = count / highest * 70;
      add('rect', { x: plot.bins.length === 1 ? position(min) - 4 : left + index * binWidth + 0.5,
        y: baseline - height, width: plot.bins.length === 1 ? 8 : binWidth - 1, height, 'data-count': count });
    });
    description = `Histogram from ${format(min)} to ${format(max)}. Counts from left to right: ${plot.bins.join(', ')}.`;
    add('text', { x: right, y: 10, 'text-anchor': 'end' }, `Highest count ${highest}`);
  }
  svg.setAttribute('viewBox', `0 0 300 ${baseline + 22}`);
  svg.setAttribute('aria-label', caption.textContent + '. ' + description);
  add('line', { x1: left, x2: right, y1: baseline, y2: baseline });
  if (min < 0 && max > 0) {
    const zero = position(0);
    add('line', { x1: zero, x2: zero, y1: 12, y2: baseline, 'stroke-dasharray': '2 3', opacity: 0.5 });
    if (zero - left > 46 && right - zero > 46) add('text', { x: zero, y: baseline + 15, 'text-anchor': 'middle' }, '0');
  }
  if (min === max) add('text', { x: position(min), y: baseline + 15, 'text-anchor': 'middle' }, format(min));
  else {
    add('text', { x: left, y: baseline + 15 }, format(min));
    add('text', { x: right, y: baseline + 15, 'text-anchor': 'end' }, format(max));
  }
  figure.append(svg);
  return figure;
}
