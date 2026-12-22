// SDK v1. The host serializes events and supplies immutable snapshots.
// These controls belong to the PageFlow fixture app only.
function step(event, state, parameters) {
  const s = state || { phase: 'idle' };
  const stop = (status, reason) => ({
    state: { phase: 'terminal', reason: reason },
    effects: [],
    status: status
  });
  const emit = (next, effect) => ({
    state: next,
    effects: [effect],
    status: 'running'
  });
  if (s.phase === 'terminal') return {state:s, effects:[], status:'terminal'};
  if (event.type === 'stop' || event.type === 'deviceLost') {
    if (s.phase === 'tap' || s.phase === 'verify') return stop('unknown', 'needsReview');
    return stop('cancelled', event.type);
  }
  if (event.type === 'start' && s.phase === 'idle') {
    return emit({phase:'read'}, {id:'read', op:'ui.read', target:'page'});
  }
  // Ignore duplicate, late and unrelated events. Run ID/epoch validation belongs to Agent.
  if (event.type !== 'result' || s.phase === 'idle' || event.effectId !== s.phase)
    return {state:s, effects:[], status:'running'};
  if (event.ok !== true) {
    return s.phase === 'read' ? stop('failed','cannotRead') : stop('unknown','needsReview');
  }
  if (s.phase === 'read') {
    if (!Number.isInteger(event.value) || event.value < 1)
      return stop('failed', 'invalidPage');
    if (event.value >= parameters.maxPages) return stop('completed', 'atLimit');
    return emit({phase:'tap', expected:event.value+1},
                {id:'tap', op:'ui.tap', target:'nextPage'});
  }
  if (s.phase === 'tap') {
    return emit({phase:'verify', expected:s.expected},
                {id:'verify',op:'ui.wait',target:'page',equals:s.expected,timeoutMs:3000});
  }
  if (s.phase === 'verify' && event.value === s.expected) return stop('completed','verified');
  return stop('unknown','unexpectedPage');
}
