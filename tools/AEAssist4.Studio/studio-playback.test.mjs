import test from 'node:test';
import assert from 'node:assert/strict';

globalThis.document = { querySelector: () => null };
const { frameAt, sampleFrame } = await import('./StudioAssets/studio-player.js');
const {
  snapAt,
  formatSignedMs,
  formatSignedTick,
  computeSignedAxisRange,
  buildOpenerRenderItems,
} = await import('./StudioAssets/studio-timeline-gantt.js');
delete globalThis.document;

test('Seeking selects the last frame at a timestamp and clamps to available samples', () => {
  const tape = [110, 113, 113, 145, 970].map(atMs => ({ atMs }));
  assert.deepEqual([-1, 110, 112, 113, 930, 970, 1200].map(t => frameAt(tape, t)), [0, 0, 0, 2, 3, 4, 4]);
  assert.equal(sampleFrame([], 0, 500), null);
});

test('Scrubbing interpolates matching actors and heading across the angle boundary without replaying expired damage', () => {
  const actor = (id, x, z, facing = 0) => ({ id, x, z, facing });
  const frames = [
    { atMs: 50, clientX: 5, clientZ: 0, hazards: [{ expiresAtMs: 99 }, { expiresAtMs: 100 }, { expiresAtMs: 101 }],
      actors: [actor(1, 0, 2, Math.PI - 0.2), actor(3, 9, 1)] },
    { atMs: 150, clientX: 9, clientZ: 2, actors: [actor(4, 0, 1), actor(1, 4, 8, -Math.PI + 0.2)] },
  ];
  const draw = sampleFrame(frames, 0, 100);
  assert.deepEqual([draw.clientX, draw.clientZ, draw.atMs], [7, 1, 100]);
  assert.deepEqual(draw.hazards, [{ expiresAtMs: 101 }]);
  assert.deepEqual(draw.actors.map(a => [a.id, a.x, a.z]), [[1, 2, 5], [3, 9, 1]]);
  assert.ok(Math.abs(draw.actors[0].facing - Math.PI) < 1e-7);
  assert.equal(sampleFrame(frames, 0, 50).hazards.length, 3);
  assert.equal(frames[0].actors[0].x, 0);
});

test('Overlapping actors remain visible and the local heading follows the shortest turn', () => {
  const actors = [{ id: 2, kind: 'Player' }, { id: 1, kind: 'Player' }, { id: 3, kind: 'Boss' }]
    .map(a => ({ ...a, x: 5, z: 4 }));
  const start = { atMs: 0, actors, clientX: 5, clientZ: 4, clientActorId: 1, clientFacingRad: Math.PI - .2 };
  const frames = [start, { ...start, atMs: 100, clientFacingRad: -Math.PI + .2 }];
  for (const t of [0, 50, 100])
    assert.deepEqual(sampleFrame(frames, t === 100 ? 1 : 0, t).actors.map(a => a.id), [2, 3]);
  assert.ok(Math.abs(sampleFrame(frames, 0, 50).clientFacingRad - Math.PI) < 1e-7);
  assert.equal(sampleFrame([{ ...start, clientActorId: null }], 0, 0).actors.length, 3);
  assert.equal(actors.length, 3);
});

test('A teleport or a gap in the recording never invents a route', () => {
  const start = { atMs: 100, ghostX: 1, ghostZ: 2 };
  const teleport = { ...start, atMs: 200, ghostX: 51 };
  const sparse = { ...start, atMs: 2400, ghostX: 11 };
  assert.equal(sampleFrame([start, teleport], 0, 150).ghostX, 1);
  assert.equal(sampleFrame([start, sparse], 0, 1100).ghostX, 1);
});

test('Gantt drags preserve phase order, impact times, and generated job constraints', () => {
  const phases = [0, 10000, 18000].map(atMs => ({ atMs }));
  const draft = { durationMs: 25000, phases };
  assert.equal(snapAt(draft, phases[0], 3100), 0);
  assert.equal(snapAt(draft, phases[1], -300), 1);
  assert.equal(snapAt(draft, phases[1], 13543, 100), 13500);
  assert.equal(snapAt(draft, phases[1], 19000), 17999);
  assert.equal(snapAt(draft, phases[2], 25000), 24999);
  const mechanic = { actionId: 22, castMs: 2400, impactOffsetMs: 2700 };
  assert.equal(snapAt(draft, mechanic, 24900), 22300);
  const window = { key: '0/OnMechanic/p1', minMs: 700, maxMs: 1500 };
  assert.equal(snapAt(draft, window, 500), 700);
  assert.equal(snapAt(draft, window, 1510), 1500);
});

test('Signed timeline axis supports multi-tier countdown openers and falls back to 0 when absent', () => {
  const draft = { durationMs: 180000, phases: [{ atMs: 0 }] };
  assert.deepEqual(computeSignedAxisRange(draft, null, ''), {
    minTimeMs: 0, maxTimeMs: 180000, spanMs: 180000, activeTier: null,
  });

  const opener = {
    mode: 'custom',
    presetId: 'standard-15s',
    optionKey: 'opener_variant',
    maxCountdownMs: 21000,
    estimatedCombatOpeningMs: 12000,
    countdownTiers: [
      {
        id: 'cd-5s',
        minStartCountdownMs: 5000,
        maxStartCountdownMs: 13999,
        steps: [
          { stepId: 'precast', actionLabel: 'Precast', triggerKind: 'dynamic_precast', offsetMs: -2500, expireOffsetMs: null, isPullInitiator: false },
          { stepId: 'pull', actionLabel: 'Pull Shot', triggerKind: 'at_pull', offsetMs: -500, expireOffsetMs: null, isPullInitiator: true },
        ],
      },
      {
        id: 'cd-15s',
        minStartCountdownMs: 14000,
        maxStartCountdownMs: null,
        steps: [
          { stepId: 'std-step', actionLabel: 'Standard Step', triggerKind: 'fixed_window', offsetMs: -15000, expireOffsetMs: -10000, isPullInitiator: false },
          { stepId: 'finish', actionLabel: 'Standard Finish', triggerKind: 'at_pull', offsetMs: -500, expireOffsetMs: null, isPullInitiator: true },
        ],
      },
      {
        id: 'cd-0s',
        minStartCountdownMs: 0,
        maxStartCountdownMs: 4999,
        steps: [],
      },
    ],
    combatOpeningSteps: [
      { index: 0, stepId: 'g1', actionLabel: 'Technical Step', lane: 'gcd', estimatedOffsetMs: 0, weave: 'asap', gcdAnchor: 0 },
      { index: 1, stepId: 'pot', actionLabel: 'Potion', lane: 'potion', estimatedOffsetMs: 700, weave: 'early', gcdAnchor: 0 },
      { index: 2, stepId: 'o1', actionLabel: 'Devilment', lane: 'ogcd', estimatedOffsetMs: 1400, weave: 'late', gcdAnchor: 0 },
      { index: 3, stepId: 'it1', actionLabel: 'Tincture', lane: 'item', estimatedOffsetMs: 2100, weave: 'late', gcdAnchor: 0 },
    ],
    sourceSpan: null,
  };

  // Default selects longest tier (cd-15s with -15000 step)
  const defaultRange = computeSignedAxisRange(draft, opener, '');
  assert.equal(defaultRange.minTimeMs, -15000);
  assert.equal(defaultRange.spanMs, 195000);
  assert.equal(defaultRange.activeTier.id, 'cd-15s');

  // Explicit tier switch to 5s and 0s
  assert.equal(computeSignedAxisRange(draft, opener, 'cd-5s').minTimeMs, -5000);
  assert.equal(computeSignedAxisRange(draft, opener, 'cd-0s').minTimeMs, 0);

  // Signed tick & ms formatting
  assert.equal(formatSignedTick(-15000), '-15s');
  assert.equal(formatSignedTick(-5000), '-5s');
  assert.equal(formatSignedTick(0), '0:00');
  assert.equal(formatSignedTick(15000), '0:15');
  assert.equal(formatSignedTick(75000), '1:15');
  assert.equal(formatSignedMs(-15000), '-00:15.000');
  assert.equal(formatSignedMs(2500), '00:02.500');

  // Opener lane render items classify countdown + combat opening lanes and preserve tooltips
  const items = buildOpenerRenderItems(opener, defaultRange.activeTier);
  assert.equal(items.length, 6);
  assert.deepEqual(items.map(i => i.openerKind), [
    'fixed-window',
    'pull-initiator',
    'opening-gcd',
    'opening-potion',
    'opening-ogcd',
    'opening-item',
  ]);
  assert.equal(items[0].durationMs, 5000); // -15000 -> -10000 expire window
  assert.equal(items[5].durationMs, 900);
  assert.ok(!items[5].tooltip.includes('axis.lane.item'));
  assert.ok(items[0].tooltip.includes('std-step'));
  assert.ok(items[0].tooltip.includes('-15000'));
  assert.ok(items[0].tooltip.includes('-10000'));
});
