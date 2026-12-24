// FR-083 (proposed) D11 / C5: when an email sign-up returns no session (the API answers 202, email
// confirmation), the plan choice cannot be shown yet. This one-time marker remembers that new registration on
// this device, so the first email sign-in with the same address opens the plan choice instead of Home.
//
// Rules kept here:
// - Set only by the sign-up screen, only after a successful sign-up without a session.
// - Used once: the first matching sign-in clears it. A marker for another email, an expired marker (7 days) or
//   an unreadable one is ignored and cleared. Existing users never have one.
// - Never blocks sign-in: any storage failure means "no marker" (Home, exactly as before).
// - Holds only the normalized email and the time; no token or password.
// Pure module: the device storage (SecureStore on the phone) is passed in, so this can be tested in Node.

const NEW_REGISTRATION_KEY = 'smartnutrition.newRegistration';
const NEW_REGISTRATION_MAX_AGE_MS = 7 * 24 * 60 * 60 * 1000;

function normalizeEmail(email) {
  return String(email ?? '').trim().toLowerCase();
}

/**
 * @param storage object with getItemAsync, setItemAsync and deleteItemAsync (expo-secure-store shape)
 * @param now clock in milliseconds (tests pass a fixed one)
 */
function createNewRegistrationMarker(storage, now = () => Date.now()) {
  async function clear() {
    try {
      await storage.deleteItemAsync(NEW_REGISTRATION_KEY);
    } catch {
      // Nothing more to do: an unreadable marker is treated as absent.
    }
  }

  return {
    /** After a successful sign-up without a session. Failures are ignored (the user is not blocked). */
    async remember(email) {
      const normalized = normalizeEmail(email);
      if (!normalized) return false;
      try {
        await storage.setItemAsync(NEW_REGISTRATION_KEY, JSON.stringify({ email: normalized, savedAt: now() }));
        return true;
      } catch {
        return false;
      }
    },

    /**
     * After a successful email sign-in. True only for the first sign-in with the registered email within
     * 7 days. Any marker found is cleared, so the plan choice is offered at most once.
     */
    async consumeFor(email) {
      let raw;
      try {
        raw = await storage.getItemAsync(NEW_REGISTRATION_KEY);
      } catch {
        return false;
      }
      if (raw == null) return false;
      await clear();
      let marker;
      try {
        marker = JSON.parse(raw);
      } catch {
        return false;
      }
      const savedAt = Number(marker?.savedAt);
      const age = now() - savedAt;
      return (
        Number.isFinite(savedAt)
        && age >= 0
        && age < NEW_REGISTRATION_MAX_AGE_MS
        && normalizeEmail(marker?.email) !== ''
        && normalizeEmail(marker.email) === normalizeEmail(email)
      );
    },
  };
}

module.exports = {
  NEW_REGISTRATION_KEY,
  NEW_REGISTRATION_MAX_AGE_MS,
  createNewRegistrationMarker,
};
