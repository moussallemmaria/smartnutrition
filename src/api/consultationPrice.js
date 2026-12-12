import { pickPricing } from '../lib/consultationPriceUi';
import { describeFailure, networkFailure, request } from './http';

// FR-067. Matches Controllers/DietitianPricingController.cs (api/account/consultation-price).
// Never send a dietitian id — the server always edits the signed-in dietitian's own price.

const PATH = '/api/account/consultation-price';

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

function failure(status, body, fallback) {
  if (status === 401) return unauthorized();
  if (status === 403) {
    return {
      ok: false,
      forbidden: true,
      kind: 'warning',
      title: body?.title || 'Consultation pricing is for dietitian accounts.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 404) {
    return {
      ok: false,
      notFound: true,
      kind: 'warning',
      title: body?.title || 'Your dietitian profile was not found.',
      fieldErrors: {},
      errors: [],
    };
  }
  if (status === 400) {
    // The server explains which rule failed in the title; show it next to the right field.
    const title = body?.title || 'The price is not valid.';
    const field = /currency|USD or LBP/i.test(title) && !/greater than zero|more than|decimal|whole/i.test(title)
      ? 'consultationCurrency'
      : 'consultationPrice';
    return { ok: false, kind: 'danger', title, fieldErrors: { [field]: title }, errors: [] };
  }
  return { ok: false, ...describeFailure(status, body, fallback) };
}

export async function getConsultationPrice(token) {
  const { status, body, networkError } = await request(PATH, { token });
  if (networkError) return networkFailure(networkError);
  if (status === 200) return { ok: true, pricing: pickPricing(body) };
  return failure(status, body, 'Your consultation price could not be loaded.');
}

/** payload: { consultationPrice, consultationCurrency } — both null clears the price. */
export async function saveConsultationPrice(token, payload) {
  const { status, body, networkError } = await request(PATH, { method: 'PUT', body: payload, token });
  if (networkError) return networkFailure(networkError);
  if (status === 200) return { ok: true, pricing: pickPricing(body) };
  return failure(status, body, 'Your consultation price could not be saved.');
}
