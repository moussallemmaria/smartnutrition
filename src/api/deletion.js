import { describeFailure, networkFailure, request } from './http';

// FR-004. The server records or cancels a deletion request for the signed-in account.
// No user id is sent. These calls do not delete the account.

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
  if (status === 200 || status === 201) return { ok: true, request: body };
  return { ok: false, ...describeFailure(status, body, 'Your deletion request could not be saved.') };
}

export async function cancelDeletion(token) {
  const { status, body, networkError } = await request('/api/account/deletion/cancel', { method: 'POST', token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) {
    return { ok: false, unauthorized: true, kind: 'warning', title: 'Your session has ended. Sign in again.', fieldErrors: {}, errors: [] };
  }
  if (status === 200) return { ok: true, request: body };
  const failure = describeFailure(
    status,
    body,
    `The deletion request could not be cancelled (HTTP ${status}).`,
  );
  if (body?.detail) failure.errors = [...failure.errors, body.detail];
  return { ok: false, ...failure };
}
