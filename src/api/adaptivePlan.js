import { describeFailure, networkFailure, request } from './http';
import { invalidateUserData } from '../lib/apiCache';
import { clearMainAppLockCache } from '../lib/mainAppLock';
import {
  pickAdaptivePlan,
  pickQuestionnaire,
  pickReviewStatus,
} from '../lib/adaptivePlanUi';

function unauthorized() {
  return {
    ok: false,
    unauthorized: true,
    kind: 'warning',
    title: 'Your session has ended. Sign in again.',
    fieldErrors: {},
    errors: [],
  };
}

export async function getPlanningReviewStatus(token) {
  const { status, body, networkError } = await request('/api/account/planning-review', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, review: pickReviewStatus(body) };
  return { ok: false, ...describeFailure(status, body, 'Planning review status could not be loaded.') };
}

export async function getPlanningQuestionnaire(token) {
  const { status, body, networkError } = await request('/api/account/planning-review/questionnaire', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) {
    return { ok: false, kind: 'warning', title: body?.title || 'There is no planning questionnaire right now.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) return { ok: true, questionnaire: pickQuestionnaire(body) };
  return { ok: false, ...describeFailure(status, body, 'The planning questionnaire could not be loaded.') };
}

export async function answerPlanningQuestion(token, questionCode, answerText) {
  const { status, body, networkError } = await request(
    `/api/account/planning-review/answers/${encodeURIComponent(questionCode)}`,
    { method: 'PUT', token, body: { answerText } },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, questionnaire: pickQuestionnaire(body) };
  return { ok: false, ...describeFailure(status, body, 'That answer could not be saved.', ['answerText']) };
}

export async function completePlanningQuestionnaire(token) {
  const { status, body, networkError } = await request('/api/account/planning-review/complete', {
    method: 'POST',
    token,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, questionnaire: pickQuestionnaire(body) };
  return { ok: false, ...describeFailure(status, body, 'The questionnaire could not be completed.') };
}

export async function generateNextAdaptivePlan(token) {
  const { status, body, networkError } = await request('/api/account/planning-review/generate', {
    method: 'POST',
    token,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 201 || status === 200) {
    // FR-054. The new plan unlocks the main app right away.
    clearMainAppLockCache();
    // FR-055. Cached plan, home and grocery data still describe the previous plan.
    invalidateUserData();
    return { ok: true, result: pickAdaptivePlan(body) };
  }
  // FR-009 blockers: keep the codes so the screen can fix or explain each one.
  if (status === 422 && Array.isArray(body?.planBlockers) && body.planBlockers.length) {
    return {
      ok: false,
      kind: 'warning',
      title: body.title || 'Your next plan could not be created yet.',
      errors: body.planBlockers.map((item) => item?.message).filter(Boolean),
      fieldErrors: {},
      blockerCodes: body.planBlockers.map((item) => item?.code).filter(Boolean),
    };
  }
  return { ok: false, ...describeFailure(status, body, 'The next adaptive plan could not be generated.') };
}
