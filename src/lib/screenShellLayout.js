// ScreenShell layout helpers. Chat screens that host a VirtualizedList must
// turn off the outer ScrollView to avoid nested-scroll warnings.

function useOuterScrollView(disableContentScroll) {
  return disableContentScroll !== true;
}

module.exports = { useOuterScrollView };
