// FR-082. A plan that expired early because a recalculation after a goal change saved new targets.

const EXPIRED_PLAN_MESSAGE =
  'Your previous meal plan has expired because your nutritional targets changed. Generate a new meal plan to follow your updated goal.';

function pickExpiredPlan(raw) {
  const value = raw?.expiredPlan ?? raw?.ExpiredPlan ?? null;
  const planId = value?.planId ?? value?.PlanId ?? null;
  if (!planId) return null;
  return {
    planId,
    startDate: value.startDate ?? value.StartDate ?? null,
    endDate: value.endDate ?? value.EndDate ?? null,
    expiredOn: value.expiredOn ?? value.ExpiredOn ?? null,
    message: EXPIRED_PLAN_MESSAGE,
  };
}

module.exports = { EXPIRED_PLAN_MESSAGE, pickExpiredPlan };
