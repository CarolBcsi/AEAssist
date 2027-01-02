import { $, state, apiWrite, escapeHtml, formatMs, replaySource, showToast, MAX_REPLAY_UPLOAD_BYTES } from './studio-shared.js';
import {
  caption as t,
  bounds,
  drawTimeline,
  snapAt,
  formatSignedMs,
  getSortedCountdownTiers,
  tierCountdownDurationMs,
} from './studio-timeline-gantt.js';

const axis = {
  draft: null, selected: null, profiles: [], profile: '', canValidate: false,
  windows: [], projection: null, opener: null, selectedTierId: '',
  edits: {}, busy: false, status: '', error: '', validation: null, archive: null,
};

function markEdited(resetJob = true) {
  if (resetJob) {
    axis.windows = [];
    axis.projection = null;
    axis.opener = null;
    axis.selectedTierId = '';
    axis.edits = {};
    if (axis.selected?.key || axis.selected?.openerGroup) axis.selected = null;
  }
  axis.status = 'edited';
  axis.error = '';
  axis.validation = axis.archive = null;
}

function selectAt(item, ms) {
  axis.selected = item;
  if (!item.openerGroup && ms !== item.atMs) {
    markEdited(!item.key);
    item.atMs = ms;
    if (item.key) axis.edits[item.key] = ms;
    else if (item.actionId !== undefined) axis.draft.events.sort((a, b) => a.atMs - b.atMs);
  }
  renderTimeline();
}

function field(label, value, update, options = {}) {
  const wrapper = document.createElement('label');
  wrapper.className = 'form-row';
  const title = document.createElement('span');
  title.textContent = t(label);
  const el = document.createElement(options.keys ? 'select' : 'input');
  if (options.keys) {
    for (const key of options.keys) el.add(new Option(t(key), key));
  } else if (options.text) {
    el.type = 'text';
    el.maxLength = 96;
  } else {
    el.type = 'number';
    el.min = options.min ?? -60000;
    el.max = options.max ?? 999999;
    el.step = 1;
  }
  el.value = value;
  el.required = true;
  el.disabled = !update || axis.busy;
  el.addEventListener('change', () => {
    const next = el.type === 'number' ? Number(el.value) : el.value.trim();
    if (el.checkValidity() && next !== '') update(next);
    else el.value = value;
  });
  wrapper.append(title, el);
  $('axis-edit').append(wrapper);
}

function renderOpenerInspector(edit, item) {
  const title = document.createElement('strong');
  title.textContent = [formatSignedMs(item.atMs), item.label].join(' · ');
  edit.append(title);
  const note = document.createElement('small');
  const groupText = item.openerGroup === 'countdown'
    ? t('openerCountdown')
    : item.openerGroup === 'combat_opening'
      ? t('openerCombatOpening')
      : t('opener');
  note.textContent = [groupText, item.tierId ? `[${item.tierId}]` : ''].filter(Boolean).join(' ');
  edit.append(note);

  if (item.openerGroup === 'countdown') {
    if (item.stepId) field('openerStepId', item.stepId, null, { text: true });
    field('openerTriggerKind', t('trigger.' + item.triggerKind) || item.triggerKind, null, { text: true });
    field('openerOffsetMs', item.offsetMs, null, { min: -120000, max: 0 });
    if (item.expireOffsetMs != null) field('openerExpireMs', item.expireOffsetMs, null, { min: -120000, max: 0 });
    field('openerPullInitiator', item.isPullInitiator ? t('yes') : t('no'), null, { text: true });
    return;
  }
  if (item.openerGroup === 'combat_opening') {
    if (item.stepId) field('openerStepId', item.stepId, null, { text: true });
    field('openerLane', t('lane.' + item.lane) || item.lane, null, { text: true });
    field('openerOffsetMs', item.estimatedOffsetMs, null, { min: 0 });
    if (item.weave) field('openerWeave', item.weave, null, { text: true });
    if (item.gcdAnchor != null) field('openerGcdAnchor', item.gcdAnchor, null, { min: 0 });
    return;
  }
  field('openerMode', t('openerMode.' + item.mode) || item.mode, null, { text: true });
  if (item.presetId) field('openerPreset', item.presetId, null, { text: true });
  if (item.optionKey) field('openerOptionKey', item.optionKey, null, { text: true });
}

function renderEditor() {
  const edit = $('axis-edit');
  const { draft, selected: item } = axis;
  edit.replaceChildren();
  if (!draft || !item) {
    edit.textContent = t('select');
    return;
  }
  if (item.openerGroup) {
    renderOpenerInspector(edit, item);
    return;
  }
  const phase = draft.phases.indexOf(item);
  const [min, max] = bounds(draft, item);
  const title = document.createElement('strong');
  title.textContent = [formatSignedMs(item.atMs), phase >= 0 ? 'P' + (phase + 1) : item.name || item.command].join(' · ');
  edit.append(title);
  const note = document.createElement('small');
  note.textContent = t(item.evidence || item.kind);
  edit.append(note);
  field('time', item.atMs, min < max ? ms => selectAt(item, snapAt(draft, item, ms)) : null, { min, max });
  if (item.key) {
    field('window', item.durationMs);
    field('start', min);
    field('end', max);
    return;
  }
  if (phase < 0) {
    const change = key => value => {
      markEdited();
      item[key] = value;
      renderTimeline();
    };
    field('name', item.name, change('name'), { text: true });
    field('action', item.actionId, change('actionId'), { min: 1 });
    field('kind', item.kind, change('kind'), { keys: ['Raidwide', 'TankBuster', 'MultiHit', 'Mechanic'] });
    field('severity', item.severity, change('severity'), { keys: ['Low', 'Medium', 'High', 'Lethal'] });
    const remaining = draft.durationMs - item.atMs;
    field('castMs', item.castMs, change('castMs'), { min: 0, max: remaining });
    field('impactMs', item.impactOffsetMs, change('impactOffsetMs'), { min: 0, max: remaining });
    if (item.targets) field('targets', item.targets);
    if (item.peakDamage) field('peak', item.peakDamage);
  }
  if (phase !== 0) {
    const remove = document.createElement('button');
    remove.disabled = axis.busy;
    remove.textContent = t('remove');
    remove.addEventListener('click', () => {
      const list = phase > 0 ? draft.phases : draft.events;
      list.splice(list.indexOf(item), 1);
      axis.selected = null;
      markEdited();
      renderTimeline();
    });
    edit.append(remove);
  }
}

function renderValidation() {
  const view = $('axis-results');
  const result = axis.validation;
  view.hidden = !result;
  if (!result) return;
  const levels = ['L1', 'L2', 'L3', 'L4', 'L5'].map(level => {
    const item = result.levels.find(it => it.level === level);
    const tone = !item ? 'skip' : !item.passed ? 'fail' : item.warningCount ? 'warn' : 'pass';
    const label = !item ? t('skip') : item.passed ? '✓' : '✕';
    return '<span class="axis-check ' + tone + '">' + level + ' ' + label +
      (item?.warningCount ? ' ⚠ ' + Number(item.warningCount) : '') + '</span>';
  });
  const findings = result.findings.map(f => {
    const line = [f.level?.toUpperCase(), f.code, f.location, f.message].filter(Boolean).join(' · ');
    return '<li>' + escapeHtml(line) + '</li>';
  });
  view.innerHTML = '<div class="btn-row">' + levels.join('') + '</div><ul>' + findings.join('') + '</ul>';
}

function syncCountdownTierSelector() {
  const wrap = $('axis-tier-wrap');
  const select = $('axis-tier');
  if (!wrap || !select) return;
  const opener = axis.opener ?? axis.projection?.opener ?? null;
  const tiers = opener && opener.mode !== 'none' ? getSortedCountdownTiers(opener) : [];
  if (tiers.length <= 1) {
    wrap.hidden = true;
    select.replaceChildren();
    return;
  }
  if (!tiers.some(tier => tier.id === axis.selectedTierId)) {
    axis.selectedTierId = tiers[0].id;
  }
  wrap.hidden = false;
  select.replaceChildren(...tiers.map(tier => {
    const secs = Math.round(tierCountdownDurationMs(tier) / 1000);
    const suffix = secs > 0 ? ` (-${secs}s)` : ' (0s)';
    const label = tier.id.includes(`${secs}s`) ? tier.id : `${tier.id}${suffix}`;
    return new Option(label, tier.id);
  }));
  select.value = axis.selectedTierId;
  select.disabled = axis.busy;
}

export function renderTimeline() {
  const { draft, busy, profiles, canValidate } = axis;
  const high = draft?.events.filter(e => ['High', 'Lethal'].includes(e.severity)).length;
  const opener = axis.opener ?? axis.projection?.opener ?? null;
  const summaryParts = draft ? [
    formatMs(draft.durationMs),
    t('phases') + ' ' + draft.phases.length,
    t('events') + ' ' + draft.events.length,
    t('high') + ' ' + high,
  ] : [];
  if (draft && opener && opener.mode && opener.mode !== 'none') {
    const openerLabel = opener.presetId || t('openerMode.' + opener.mode);
    summaryParts.push(`${t('opener')} ${openerLabel}`);
  }
  $('axis-summary').textContent = summaryParts.join(' · ');
  const territory = $('axis-territory');
  territory.disabled = !draft || busy;
  territory.value = draft?.territoryId || '';
  const job = $('axis-job');
  job.replaceChildren(...profiles.map(p => new Option(p, p)));
  job.value = axis.profile;
  job.disabled = !draft || busy || !profiles.length;
  $('axis-from-replay').disabled = $('axis-input').disabled = busy;
  $('axis-add-phase').disabled = $('axis-add-event').disabled = !draft || busy;
  $('axis-generate').disabled = !draft || !draft.territoryId || busy || !job.value;
  $('axis-validate').disabled = $('axis-generate').disabled || !canValidate;
  $('axis-export').disabled = !axis.archive || busy;
  syncCountdownTierSelector();
  const status = $('axis-status');
  status.textContent = axis.error || [
    axis.status && t(axis.status),
    draft && !profiles.length ? t('noCli') : draft && !canValidate ? t('noAcr') : '',
  ].filter(Boolean).join(' ');
  status.className = axis.error || axis.status === 'failed' ? 'fail' : axis.status === 'passed' ? 'pass' : '';
  renderEditor();
  renderValidation();
  if (state.activeTab === 'timeline') drawTimeline(axis, selectAt);
}

async function request(path, body, pending, complete) {
  if (axis.busy) return;
  axis.busy = true;
  axis.error = '';
  axis.status = pending;
  renderTimeline();
  try {
    const { ok, data } = await apiWrite('POST', '/api/timeline/' + path, body);
    if (!ok || !data?.ok) throw new Error(data?.error || ('HTTP ' + path));
    complete(data);
  } catch (error) {
    axis.error = error.message;
  } finally {
    axis.busy = false;
    renderTimeline();
  }
}

function analyze(source) {
  return request('analyze', source, 'reading', data => {
    markEdited();
    Object.assign(axis, {
      draft: data.draft, profile: data.profile, profiles: data.profiles, canValidate: data.canValidate,
      selected: data.draft.events.find(e => e.severity === 'High' || e.severity === 'Lethal')
        || data.draft.events[0] || data.draft.phases[0], status: 'ready',
    });
    $('axis-gantt').scrollLeft = $('axis-gantt').scrollTop = 0;
  });
}

function generate(validate) {
  const { profile, draft, edits } = axis;
  axis.validation = axis.archive = null;
  return request('generate', { draft, profile, edits, validate }, validate ? 'checking' : 'building', data => {
    axis.windows = data.windows || [];
    axis.projection = data.projection ?? null;
    axis.opener = data.opener ?? data.projection?.opener ?? null;
    const tiers = getSortedCountdownTiers(axis.opener);
    if (!tiers.some(tier => tier.id === axis.selectedTierId)) {
      axis.selectedTierId = tiers[0]?.id || '';
    }
    if (axis.selected?.key) axis.selected = axis.windows.find(e => e.key === axis.selected.key) || null;
    else if (axis.selected?.openerGroup) axis.selected = null;
    axis.archive = data.archive;
    axis.validation = data.validation;
    axis.status = validate ? (data.validation?.passed ? 'passed' : 'failed') : 'generated';
  });
}

function useReplay() {
  if (!['fflogs', 'combatlog'].includes(state.replay.rawKind) ||
      (!state.replay.rawText && !state.replay.inputPath)) {
    showToast(t('noReplay'), 'error');
    return;
  }
  return analyze({ ...replaySource(), inputKind: state.replay.rawKind });
}

function addPhase() {
  const { draft, selected } = axis;
  const at = Math.max(0, selected?.atMs ?? 0);
  const index = draft.phases.findLastIndex(p => p.atMs <= at);
  const end = draft.phases[index + 1]?.atMs ?? draft.durationMs;
  const start = draft.phases[index].atMs;
  if (end - start < 2) return showToast(t('noTime'), 'error');
  const item = { atMs: at === start ? Math.floor((start + end) / 2) : at, evidence: 'manual' };
  draft.phases.splice(index + 1, 0, item);
  markEdited();
  selectAt(item, item.atMs);
}

function addEvent() {
  const { draft, selected } = axis;
  const atMs = Math.max(0, Math.min(draft.durationMs - 1, selected?.atMs || 0));
  const item = { atMs, actionId: 0, name: t('Mechanic'), kind: 'Mechanic', severity: 'Low',
    castMs: 0, impactOffsetMs: 0, evidence: 'manual' };
  draft.events.push(item);
  markEdited();
  selectAt(item, atMs);
}

export function bindTimeline(switchTab) {
  const drop = $('axis-drop');
  const file = $('axis-input');
  async function load(input) {
    if (!input || axis.busy) return;
    if (input.size > MAX_REPLAY_UPLOAD_BYTES) return showToast(t('large'), 'error');
    try {
      const inputContent = await input.text();
      await analyze({ inputContent, inputKind: input.name.toLowerCase().endsWith('.jsonl') ? 'combat-log' : 'fflogs' });
    } catch (e) { showToast(e.message, 'error'); }
  }
  file.onchange = () => { load(file.files[0]); file.value = ''; };
  drop.ondragover = e => e.preventDefault();
  drop.ondrop = e => { e.preventDefault(); load(e.dataTransfer.files[0]); };
  $('btn-open-timeline').onclick = () => { switchTab('timeline'); useReplay(); };
  $('axis-from-replay').onclick = useReplay;
  $('axis-generate').onclick = () => generate(false);
  $('axis-validate').onclick = () => generate(true);
  $('axis-zoom').onchange = renderTimeline;
  $('axis-tier').onchange = e => {
    axis.selectedTierId = e.target.value;
    if (axis.selected?.openerGroup === 'countdown') axis.selected = null;
    renderTimeline();
  };
  $('axis-add-phase').onclick = addPhase;
  $('axis-add-event').onclick = addEvent;
  $('axis-territory').onchange = e => {
    if (e.target.checkValidity()) axis.draft.territoryId = Number(e.target.value);
    markEdited();
    renderTimeline();
  };
  $('axis-job').onchange = e => {
    axis.profile = e.target.value;
    markEdited();
    renderTimeline();
  };
  $('axis-export').onclick = () => {
    if (!axis.archive) return;
    const link = document.createElement('a');
    const bytes = Uint8Array.from(atob(axis.archive), c => c.charCodeAt(0));
    link.href = URL.createObjectURL(new Blob([bytes], { type: 'application/zip' }));
    link.download = 'timeline-' + axis.draft.territoryId + '-' + axis.profile + '.zip';
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
  };
}
