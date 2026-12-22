function resolveStatus(manual, automated, view, complete, stale = false) {
  if (view === 'manual') return manual
  const result = { passed: 2, failed: 3, blocked: 4, skipped: 0 }[automated] ?? 0
  const auto = stale && result === 2 ? 5 : result
  if (view === 'auto') return auto
  if (manual === 3 || auto === 3) return 3
  if (manual === 4 || auto === 4) return 4
  if (manual === 5) return 5
  if (automated === 'skipped' && complete) return 0
  if (manual === 2 || manual === 6) return manual
  if (auto === 5) return 5
  if (auto === 2) return complete ? 2 : 1
  return manual
}
if (typeof module !== 'undefined') module.exports = resolveStatus
