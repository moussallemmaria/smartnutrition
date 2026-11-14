// FR-009. Where the profile editor goes after saving. Only known in-app routes
// are accepted, so a crafted link cannot send the user anywhere else.
const RETURN_ROUTES = Object.freeze({
  'nutrition-assessment': '/nutrition-assessment',
});

const DEFAULT_ROUTE = '/profile';

function resolveReturnRoute(returnTo) {
  const key = Array.isArray(returnTo) ? returnTo[0] : returnTo;
  if (typeof key === 'string' && Object.prototype.hasOwnProperty.call(RETURN_ROUTES, key)) {
    return RETURN_ROUTES[key];
  }
  return DEFAULT_ROUTE;
}

module.exports = { DEFAULT_ROUTE, resolveReturnRoute };
