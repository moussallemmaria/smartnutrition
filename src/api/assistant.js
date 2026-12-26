import { describeFailure, networkFailure, request } from './http';
import {
  pickAccess,
  pickAskResult,
  pickConversation,
  pickConversationSummaries,
} from '../lib/assistantUi';

// Longer than the server's longest AI wait (60 s), and never sent again automatically: a second send could be
// answered, stored and counted twice (NFR-008).
const ASK_TIMEOUT_MS = 75000;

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

export async function getAssistantAccess(token) {
  const { status, body, networkError } = await request('/api/account/assistant/access', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, access: pickAccess(body) };
  return { ok: false, ...describeFailure(status, body, 'Assistant access could not be loaded.') };
}

export async function listAssistantConversations(token) {
  const { status, body, networkError } = await request('/api/account/assistant/conversations', { token });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, conversations: pickConversationSummaries(body) };
  return { ok: false, ...describeFailure(status, body, 'Conversations could not be loaded.') };
}

export async function createAssistantConversation(token) {
  const { status, body, networkError } = await request('/api/account/assistant/conversations', {
    method: 'POST',
    token,
    // Sent once: a repeat would store a second one when only the answer was lost.
    retry: false,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 201 || status === 200) return { ok: true, conversation: pickConversation(body) };
  if (status === 402) {
    return {
      ok: false,
      subscriptionRequired: true,
      kind: 'warning',
      title: body?.title || 'The AI nutrition assistant needs a Premium subscription for more use.',
      fieldErrors: {},
      errors: [],
    };
  }
  return { ok: false, ...describeFailure(status, body, 'A conversation could not be started.') };
}

export async function getAssistantConversation(token, conversationId) {
  const { status, body, networkError } = await request(
    `/api/account/assistant/conversations/${encodeURIComponent(conversationId)}`,
    { token },
  );
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 404) return { ok: false, kind: 'warning', title: 'That conversation was not found.', fieldErrors: {}, errors: [] };
  if (status === 200) return { ok: true, conversation: pickConversation(body) };
  return { ok: false, ...describeFailure(status, body, 'The conversation could not be loaded.') };
}

export async function askAssistant(token, { conversationId, body: text }) {
  const { status, body, networkError } = await request('/api/account/assistant/messages', {
    method: 'POST',
    token,
    body: { conversationId: conversationId || undefined, body: text },
    timeoutMs: ASK_TIMEOUT_MS,
    retry: false,
  });
  if (networkError) return networkFailure(networkError);
  if (status === 401) return unauthorized();
  if (status === 200) return { ok: true, ...pickAskResult(body) };
  if (status === 402) {
    return {
      ok: false,
      subscriptionRequired: true,
      kind: 'warning',
      title:
        body?.title ||
        "You've used the Free plan's AI nutrition assistant allowance. More questions need Premium.",
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 503) {
    return {
      ok: false,
      providerUnavailable: true,
      kind: 'warning',
      title: body?.title || 'The AI nutrition assistant is temporarily unavailable.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 400) {
    return { ok: false, ...describeFailure(status, body, 'Check your question and try again.', ['body']) };
  }
  return { ok: false, ...describeFailure(status, body, 'Your question could not be sent.') };
}
