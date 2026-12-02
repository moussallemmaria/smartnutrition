// FR-003. Decide when Profile should reload on AppState changes without
// duplicating the forced sync that useFocusEffect already runs on focus.

/**
 * @param {string | null | undefined} previousState
 * @param {string | null | undefined} nextState
 * @param {boolean} isFocused
 * @returns {boolean}
 */
function shouldReloadProfileOnAppState(previousState, nextState, isFocused) {
  if (!isFocused) return false;
  if (nextState !== 'active') return false;
  return previousState === 'inactive' || previousState === 'background';
}

module.exports = {
  shouldReloadProfileOnAppState,
};
