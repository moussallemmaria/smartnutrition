import { describeFailure, networkFailure, request } from './http';
import { toDeletionRequestView } from '../lib/deletionUi';

// FR-004. The server records, reports, or cancels a deletion request for the signed-in account.
// No user id is sent. These calls do not delete the account.

export async function getDeletionStatus(token) {
  const { status, body, networkError } = await request('/api/account/deletion', { method: 'GET', token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) {
    return { ok: true, request: toDeletionRequestView(body?.active ?? body?.Active ?? null) };
  }
  return { ok: false, ...describeFailure(status, body, 'The deletion status could not be loaded.') };
}

export async function requestDeletion(token) {
  const { status, body, networkError } = await request('/api/account/deletion', { method: 'POST', token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return {
      ok: false,
      unauthorized: body?.title?.includes('Sign in again') ? false : true,
      kind: 'warning',
      title: body?.title || 'Your session has ended. Sign in again.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 200 || status === 201) {
    return { ok: true, request: toDeletionRequestView(body) };
  }
  return { ok: false, ...describeFailure(status, body, 'Your deletion request could not be saved.') };
}

export async function cancelDeletion(token) {
  const { status, body, networkError } = await request('/api/account/deletion/cancel', { method: 'POST', token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) {
    return { ok: true, request: toDeletionRequestView(body) };
  }
  const failure = describeFailure(
    status,
    body,
    `The deletion request could not be cancelled (HTTP ${status}).`,
  );
  if (body?.detail) failure.errors = [...failure.errors, body.detail];
  return { ok: false, ...failure };
}
