import { $, formatMs } from './studio-shared.js';
import { tr } from './studio-i18n.js';

export const caption = key => tr('axis.' + key);
const estimatedLoss = item => ['hp-delta', 'hp-peak', 'party-hp-delta', 'party-hp-peak'].includes(item.evidence);

const LABEL_COL_WIDTH = 88;
const CANVAS_PAD_WIDTH = 114;

export function formatSignedMs(ms) {
  const n = Math.round(Number(ms) || 0);
  if (n < 0) return '-' + formatMs(Math.abs(n));
  return formatMs(n);
}

export function formatSignedTick(ms) {
  const n = Math.round(Number(ms) || 0);
  if (n === 0) return '0:00';
  const sign = n < 0 ? '-' : '';
  const absSec = Math.round(Math.abs(n) / 1000);
  if (n < 0 && absSec < 60) return `-${absSec}s`;
  const m = Math.floor(absSec / 60);
  const s = absSec % 60;
  return `${sign}${m}:${String(s).padStart(2, '0')}`;
}

export function getSortedCountdownTiers(opener) {
  const tiers = Array.isArray(opener?.countdownTiers) ? opener.countdownTiers : [];
  return [...tiers].sort((a, b) => (Number(b?.minStartCountdownMs) || 0) - (Number(a?.minStartCountdownMs) || 0));
}

export function tierCountdownDurationMs(tier) {
  if (!tier) return 0;
  const minStart = Math.max(0, Number(tier.minStartCountdownMs) || 0);
  const steps = Array.isArray(tier.steps) ? tier.steps : [];
  let earliest = 0;
  for (const step of steps) {
    const off = Number(step?.offsetMs) || 0;
    if (off < 0 && -off > earliest) earliest = -off;
  }
  return Math.max(minStart, earliest);
}

export function resolveActiveCountdownTier(opener, selectedTierId) {
  const tiers = getSortedCountdownTiers(opener);
  if (!tiers.length) return null;
  if (selectedTierId) {
    const matched = tiers.find(t => t.id === selectedTierId);
    if (matched) return matched;
  }
  return tiers[0];
}

export function computeSignedAxisRange(draft, opener, selectedTierId) {
  const maxTimeMs = Math.max(1, Number(draft?.durationMs) || 1);
  const activeTier = opener && opener.mode !== 'none'
    ? resolveActiveCountdownTier(opener, selectedTierId)
    : null;
  let countdownMs = 0;
  if (activeTier) {
    const tierMs = tierCountdownDurationMs(activeTier);
    const explicitlySelected = Boolean(selectedTierId && activeTier.id === selectedTierId);
    countdownMs = explicitlySelected
      ? tierMs
      : (tierMs || Math.max(0, Number(opener?.maxCountdownMs) || 0));
  } else if (opener && opener.mode !== 'none') {
    countdownMs = Math.max(0, Number(opener.maxCountdownMs) || 0);
  }
  const minTimeMs = countdownMs > 0 ? -countdownMs : 0;
  return { minTimeMs, maxTimeMs, spanMs: maxTimeMs - minTimeMs, activeTier };
}

export function classifyCountdownStepKind(step) {
  if (step?.isPullInitiator) return 'pull-initiator';
  const kind = String(step?.triggerKind || '').toLowerCase();
  if (kind === 'dynamic_precast') return 'dynamic-precast';
  if (kind === 'after_previous_step') return 'after-previous';
  if (kind === 'at_pull') return 'at-pull';
  return 'fixed-window';
}

export function classifyOpeningStepKind(step) {
  const lane = String(step?.lane || 'gcd').toLowerCase();
  if (lane === 'potion') return 'opening-potion';
  if (lane === 'item') return 'opening-item';
  if (lane === 'ogcd') return 'opening-ogcd';
  return 'opening-gcd';
}

export function buildOpenerRenderItems(opener, activeTier) {
  if (!opener || opener.mode === 'none') return [];
  const items = [];
  const tierSteps = Array.isArray(activeTier?.steps) ? activeTier.steps : [];
  for (let i = 0; i < tierSteps.length; i++) {
    const step = tierSteps[i];
    const atMs = Math.min(0, Math.round(Number(step?.offsetMs) || 0));
    const expireMs = step?.expireOffsetMs != null && Number.isFinite(Number(step.expireOffsetMs))
      ? Math.min(0, Math.round(Number(step.expireOffsetMs)))
      : null;
    const durationMs = expireMs != null && expireMs > atMs ? Math.max(400, expireMs - atMs) : 1200;
    const openerKind = classifyCountdownStepKind(step);
    const label = step?.actionLabel || step?.stepId || caption('openerCountdown');
    const triggerKey = 'trigger.' + String(step?.triggerKind || 'fixed_window').toLowerCase();
    const triggerText = caption(triggerKey);
    const parts = [
      label,
      step?.stepId ? `[${step.stepId}]` : '',
      triggerText !== 'axis.' + triggerKey ? triggerText : (step?.triggerKind || ''),
      `${formatSignedMs(atMs)} (${atMs} ms)`,
      expireMs != null ? `→ ${formatSignedMs(expireMs)} (${expireMs} ms)` : '',
      step?.isPullInitiator ? `[${caption('openerPullInitiator')}]` : '',
    ].filter(Boolean);
    items.push({
      openerKey: `opener:cd:${activeTier?.id || 'default'}:${step?.stepId || i}`,
      openerGroup: 'countdown',
      openerKind,
      atMs,
      durationMs,
      label,
      tooltip: parts.join(' · '),
      stepId: step?.stepId || '',
      actionLabel: label,
      triggerKind: String(step?.triggerKind || 'fixed_window'),
      offsetMs: atMs,
      expireOffsetMs: expireMs,
      isPullInitiator: Boolean(step?.isPullInitiator),
      tierId: activeTier?.id || '',
      mode: opener.mode || 'custom',
      presetId: opener.presetId || null,
      optionKey: opener.optionKey || null,
    });
  }

  const openingSteps = Array.isArray(opener.combatOpeningSteps) ? opener.combatOpeningSteps : [];
  for (let i = 0; i < openingSteps.length; i++) {
    const step = openingSteps[i];
    const atMs = Math.max(0, Math.round(Number(step?.estimatedOffsetMs) || 0));
    const lane = String(step?.lane || 'gcd').toLowerCase();
    const openerKind = classifyOpeningStepKind(step);
    const durationMs = lane === 'gcd' ? 2300 : (lane === 'potion' || lane === 'item') ? 900 : 700;
    const index = Number.isFinite(Number(step?.index)) ? Number(step.index) : i;
    const label = step?.actionLabel || step?.stepId || `#${index + 1}`;
    const laneText = caption('lane.' + lane);
    const parts = [
      `#${index + 1} ${label}`,
      step?.stepId ? `[${step.stepId}]` : '',
      laneText !== 'axis.lane.' + lane ? laneText : lane,
      `${formatSignedMs(atMs)} (${atMs} ms)`,
      step?.weave ? `weave: ${step.weave}` : '',
      step?.gcdAnchor != null ? `GCD #${step.gcdAnchor}` : '',
    ].filter(Boolean);
    items.push({
      openerKey: `opener:co:${index}:${step?.stepId || i}`,
      openerGroup: 'combat_opening',
      openerKind,
      atMs,
      durationMs,
      label,
      tooltip: parts.join(' · '),
      index,
      stepId: step?.stepId || '',
      actionLabel: label,
      lane,
      estimatedOffsetMs: atMs,
      weave: step?.weave || 'asap',
      gcdAnchor: step?.gcdAnchor ?? null,
      mode: opener.mode || 'custom',
      presetId: opener.presetId || null,
      optionKey: opener.optionKey || null,
    });
  }

  if (!items.length) {
    const modeText = caption('openerMode.' + (opener.mode || 'inherit'));
    const label = opener.presetId ? `${modeText}: ${opener.presetId}` : modeText;
    items.push({
      openerKey: `opener:info:${opener.mode || 'inherit'}:${opener.presetId || ''}`,
      openerGroup: 'info',
      openerKind: 'opener-info',
      atMs: 0,
      durationMs: 4000,
      label,
      tooltip: [label, opener.optionKey ? `${caption('openerOptionKey')}: ${opener.optionKey}` : ''].filter(Boolean).join(' · '),
      mode: opener.mode || 'inherit',
      presetId: opener.presetId || null,
      optionKey: opener.optionKey || null,
    });
  }

  items.sort((a, b) => a.atMs - b.atMs);
  return items;
}

export function bounds(draft, item) {
  if (item.openerGroup) return [item.atMs, item.atMs];
  if (item.key) return [item.minMs, item.maxMs];
  if (item.actionId !== undefined)
    return [0, draft.durationMs - Math.max(1, item.castMs, item.impactOffsetMs)];
  const index = draft.phases.indexOf(item);
  if (index <= 0) return [0, 0];
  return [draft.phases[index - 1].atMs + 1, (draft.phases[index + 1]?.atMs ?? draft.durationMs) - 1];
}

export function snapAt(draft, item, atMs, snap = 1) {
  const [min, max] = bounds(draft, item);
  return Math.max(min, Math.min(max, Math.round(atMs / snap) * snap));
}

function element(tag, style, text) {
  const el = document.createElement(tag);
  el.className = style;
  if (text) el.textContent = text;
  return el;
}

function drawItem(row, item, draft, scale, xOf, label, selected, locked, onChange, level) {
  const block = element('button', 'axis-block', label);
  block.classList.toggle('selected', selected === item);
  block.classList.toggle('high', item.severity === 'High' || item.severity === 'Lethal');
  block.classList.toggle('estimated', ['targetable', 'damage-peak'].includes(item.evidence) || estimatedLoss(item));
  block.dataset.kind = item.kind || 'phase';
  const [min, max] = bounds(draft, item);
  const editable = !locked && min < max;
  const phase = draft.phases.indexOf(item);
  const duration = phase >= 0
    ? (draft.phases[phase + 1]?.atMs ?? draft.durationMs) - item.atMs
    : item.durationMs ?? Math.max(item.castMs, item.impactOffsetMs);
  block.disabled = locked;
  block.style.top = 5 + 28 * level + 'px';
  block.style.left = xOf(item.atMs) + 'px';
  block.style.width = Math.max(12, duration * scale - 1) + 'px';
  if (duration * scale < 40) block.textContent = '';
  block.title = formatSignedMs(item.atMs) + ' · ' + label;
  block.setAttribute('aria-label', block.title);
  if (editable) {
    block.addEventListener('pointerdown', event => {
      if (event.button !== 0 || !event.isPrimary) return;
      block.setPointerCapture(event.pointerId);
      const x = event.clientX;
      let at = item.atMs;
      block.classList.add('dragging');
      block.onpointermove = move => {
        if (Math.abs(move.clientX - x) < 3) at = item.atMs;
        else at = snapAt(draft, item, item.atMs + (move.clientX - x) / scale, 100);
        block.style.left = xOf(at) + 'px';
        block.textContent = formatSignedMs(at);
      };
      const finish = cancel => {
        block.onpointermove = block.onpointerup = block.onpointercancel = block.onlostpointercapture = null;
        block.classList.remove('dragging');
        if (block.hasPointerCapture(event.pointerId)) block.releasePointerCapture(event.pointerId);
        onChange(item, cancel ? item.atMs : at);
      };
      block.onpointerup = () => finish(false);
      block.onpointercancel = block.onlostpointercapture = () => finish(true);
    });
  }
  block.addEventListener('click', event => {
    if (!editable || event.detail === 0) onChange(item, item.atMs);
  });
  row.append(block);
}

function drawOpenerItem(row, item, scale, xOf, selected, locked, onChange, level) {
  const isChip = item.openerKind === 'opening-ogcd' || item.openerKind === 'opening-potion' || item.openerKind === 'opening-item';
  const minW = item.openerKind === 'opener-info' ? 96 : isChip ? 16 : 20;
  const widthPx = Math.max(minW, item.durationMs * scale - 1);
  const block = element('button', 'axis-block axis-opener-block', item.label);
  block.classList.toggle('selected', selected?.openerKey != null && selected.openerKey === item.openerKey);
  block.dataset.kind = 'opener';
  block.dataset.openerKind = item.openerKind;
  block.disabled = locked;
  block.style.top = 5 + 28 * level + 'px';
  block.style.left = xOf(item.atMs) + 'px';
  block.style.width = widthPx + 'px';
  if (widthPx < 36) block.textContent = '';
  block.title = item.tooltip;
  block.setAttribute('aria-label', item.tooltip);
  block.addEventListener('click', () => onChange(item, item.atMs));
  row.append(block);
  return widthPx;
}

export function drawTimeline({ draft, windows, opener, projection, selectedTierId, selected, busy }, onChange) {
  const view = $('axis-gantt');
  const oldX = view.scrollLeft, oldY = view.scrollTop;
  if (!draft) {
    $('axis-events').replaceChildren();
    view.replaceChildren(element('p', 'axis-empty', caption('empty')));
    return;
  }

  const resolvedOpener = opener ?? projection?.opener ?? null;
  const { minTimeMs, maxTimeMs, spanMs, activeTier } = computeSignedAxisRange(draft, resolvedOpener, selectedTierId);
  const hasPrePull = minTimeMs < 0;
  const scale = Math.max((view.clientWidth - CANVAS_PAD_WIDTH) / spanMs, Number($('axis-zoom').value) / 1000);
  const xOf = ms => (ms - minTimeMs) * scale;
  const zeroX = xOf(0);
  const canvas = element('div', 'axis-tracks');
  const width = spanMs * scale;
  canvas.style.width = width + CANVAS_PAD_WIDTH + 'px';

  const addRow = (name, kind, badgeText = '') => {
    const row = element('div', 'axis-row');
    row.dataset.track = kind;
    const labelEl = element('div', 'axis-label', badgeText ? '' : name);
    if (badgeText) {
      labelEl.classList.add('axis-label-stacked');
      labelEl.append(element('span', 'axis-label-title', name), element('span', 'axis-opener-badge', badgeText));
    }
    const track = element('div', 'axis-track');
    if (hasPrePull && kind !== 'ticks') {
      const shade = element('div', 'axis-prepull-shade');
      shade.style.width = zeroX + 'px';
      track.append(shade);
    }
    row.append(labelEl, track);
    canvas.append(row);
    return track;
  };

  const ruler = addRow('mm:ss', 'ticks');
  const step = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800].find(n => n * 1000 * scale >= 72) || 3600;
  canvas.style.setProperty('--axis-spacing', scale * step * 1000 + 'px');
  canvas.style.setProperty('--axis-zero-x', zeroX + 'px');

  if (hasPrePull) {
    const rulerShade = element('div', 'axis-prepull-shade axis-prepull-shade-ruler');
    rulerShade.style.width = zeroX + 'px';
    ruler.append(rulerShade);

    const negTicks = [];
    for (let sec = -step; sec * 1000 >= minTimeMs; sec -= step) negTicks.push(sec * 1000);
    const earliestNeg = negTicks[negTicks.length - 1];
    if (earliestNeg === undefined || (earliestNeg - minTimeMs) * scale >= 48) {
      negTicks.push(minTimeMs);
    }
    negTicks.reverse();
    for (const ms of negTicks) {
      if ((0 - ms) * scale < 34) continue;
      const tick = element('span', 'axis-tick axis-tick-prepull', formatSignedTick(ms));
      tick.style.left = xOf(ms) + 'px';
      ruler.append(tick);
    }
  }

  const zeroTick = element(
    'span',
    hasPrePull ? 'axis-tick axis-tick-pull' : 'axis-tick',
    hasPrePull ? caption('pullZero') : '0:00'
  );
  zeroTick.style.left = zeroX + 'px';
  ruler.append(zeroTick);

  for (let sec = step; sec * 1000 < maxTimeMs; sec += step) {
    const tick = element('span', 'axis-tick', formatSignedTick(sec * 1000));
    tick.style.left = xOf(sec * 1000) + 'px';
    ruler.append(tick);
  }

  const phases = addRow(caption('phase'), 'phase');
  draft.phases.forEach((item, i) => drawItem(phases, item, draft, scale, xOf, 'P' + (i + 1), selected, busy, onChange, 0));

  const openerItems = buildOpenerRenderItems(resolvedOpener, activeTier);
  if (openerItems.length) {
    const badge = resolvedOpener.presetId || caption('openerMode.' + (resolvedOpener.mode || 'custom'));
    const openerRow = addRow(caption('opener'), 'opener', badge);
    const ends = [];
    for (const item of openerItems) {
      const start = xOf(item.atMs);
      const isChip = item.openerKind === 'opening-ogcd' || item.openerKind === 'opening-potion' || item.openerKind === 'opening-item';
      const minW = item.openerKind === 'opener-info' ? 96 : isChip ? 16 : 20;
      const visualW = Math.max(minW, item.durationMs * scale);
      let level = ends.findIndex(end => end + 2 <= start);
      if (level < 0) level = ends.length;
      ends[level] = start + visualW;
      drawOpenerItem(openerRow, item, scale, xOf, selected, busy, onChange, level);
    }
    openerRow.style.minHeight = 8 + 28 * Math.max(1, ends.length) + 'px';
  }

  for (const kind of ['Raidwide', 'TankBuster', 'MultiHit', 'Mechanic', 'mitigation', 'burst', 'hold']) {
    const items = [...draft.events, ...windows].filter(e => e.kind === kind).sort((a, b) => a.atMs - b.atMs);
    if (!items.length && !['Mechanic', 'mitigation', 'burst'].includes(kind)) continue;
    const row = addRow(caption(kind), kind);
    const ends = [];
    for (const item of items) {
      const start = xOf(item.atMs);
      let level = ends.findIndex(end => end + 2 <= start);
      if (level < 0) level = ends.length;
      ends[level] = start + Math.max(12, (item.durationMs ?? Math.max(item.castMs, item.impactOffsetMs)) * scale);
      drawItem(row, item, draft, scale, xOf, item.name || item.command, selected, busy, onChange, level);
    }
    row.style.minHeight = 8 + 28 * Math.max(1, ends.length) + 'px';
  }

  if (hasPrePull) {
    const pullLine = element('div', 'axis-pull-line');
    pullLine.style.left = (LABEL_COL_WIDTH + zeroX) + 'px';
    pullLine.setAttribute('aria-hidden', 'true');
    canvas.append(pullLine);
  }

  view.replaceChildren(canvas);
  view.scrollLeft = oldX;
  view.scrollTop = oldY;
  drawEventRows(draft, windows, selected, busy, onChange);
}

function drawEventRows(draft, windows, selected, busy, onChange) {
  const view = $('axis-events');
  const list = document.createElement('div');
  const previous = view.scrollTop;
  const items = [...draft.events, ...windows].sort((a, b) => a.atMs - b.atMs);
  const header = element('div', 'axis-event-row axis-event-head');
  for (const key of ['time', 'kind', 'name', 'severity', 'peak'])
    header.append(element('span', '', caption(key)));
  list.append(header);
  let selection;
  for (const item of items) {
    const row = element('button', 'axis-event-row');
    row.classList.toggle('selected', item === selected);
    if (item === selected) selection = row;
    row.disabled = busy;
    const id = '#' + item.actionId;
    const label = item.actionId === undefined ? item.command : !item.name || item.name === id ? id : item.name + ' · ' + id;
    const risk = ['Lethal', 'High'].includes(item.severity) ? 'risk' : '';
    const damage = item.peakDamage ? (estimatedLoss(item) ? '≈ ' : '') + item.peakDamage : '—';
    row.append(element('span', 'mono', String(item.atMs)), element('span', '', caption(item.kind)),
      element('span', '', label), element('span', risk, item.severity
        ? (item.evidence === 'damage-peak' ? '≈ ' : '') + caption(item.severity) : '—'),
      element('span', risk, damage));
    row.title = formatSignedMs(item.atMs) + ' · ' + label;
    row.onclick = () => onChange(item, item.atMs);
    list.append(row);
  }
  view.replaceChildren(list);
  view.scrollTop = previous;
  if (selection && (selection.offsetTop < previous + 28 || selection.offsetTop > previous + view.clientHeight - 30))
    view.scrollTop = Math.max(0, selection.offsetTop - view.clientHeight / 2);
}
