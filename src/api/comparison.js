import { describeFailure, networkFailure, request } from './http';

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

function pickItem(raw) {
  if (!raw) return null;
  return {
    bodyAssessmentId: raw.bodyAssessmentId ?? raw.BodyAssessmentId ?? null,
    createdAt: raw.createdAt ?? raw.CreatedAt ?? null,
    estimateSummary: raw.estimateSummary ?? raw.EstimateSummary ?? '',
    isSimulated: raw.isSimulated ?? raw.IsSimulated ?? false,
    photoRetentionStatus: raw.photoRetentionStatus ?? raw.PhotoRetentionStatus ?? null,
    photosRetained: raw.photosRetained ?? raw.PhotosRetained ?? false,
    hasBodyPhotos: raw.hasBodyPhotos ?? raw.HasBodyPhotos ?? false,
  };
}

export async function listComparableBodyAssessments(token) {
  const { status, body, networkError } = await request('/api/account/body-assessments', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status !== 200) {
    return { ok: false, ...describeFailure(status, body, 'Comparable assessments could not be loaded.') };
  }

  const items = (body?.items ?? body?.Items ?? []).map(pickItem).filter((item) => item.bodyAssessmentId);
  return {
    ok: true,
    items,
    totalAssessmentCount: body?.totalAssessmentCount ?? body?.TotalAssessmentCount ?? items.length,
    comparableCount: body?.comparableCount ?? body?.ComparableCount ?? items.length,
  };
}

export async function compareBodyAssessments(token, earlierId, newerId) {
  const query = new URLSearchParams({
    earlierId,
    newerId,
  });
  const { status, body, networkError } = await request(
    `/api/account/body-assessments/comparison?${query.toString()}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status !== 200) {
    return { ok: false, ...describeFailure(status, body, 'The comparison could not be loaded.') };
  }

  const rows = (body?.rows ?? body?.Rows ?? []).map((row) => ({
    id: row.id ?? row.Id,
    label: row.label ?? row.Label,
    earlier: row.earlier ?? row.Earlier,
    newer: row.newer ?? row.Newer,
    change: row.change ?? row.Change,
  }));

  return {
    ok: true,
    earlier: pickItem(body?.earlier ?? body?.Earlier),
    newer: pickItem(body?.newer ?? body?.Newer),
    rows,
    limitationNotice: body?.limitationNotice ?? body?.LimitationNotice ?? '',
  };
}
