import { router, useLocalSearchParams } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { signIn } from '../api/auth';
import {
  AuthErrorMessage,
  AuthLayout,
  AuthPrimaryButton,
  AuthSecondaryAction,
  AuthTextField,
} from '../components/AuthLayout';
import { AuthOAuthButtons, AuthOAuthUnavailableNote } from '../components/AuthOAuthButtons';
import { AUTH_COPY, AUTH_ROUTES } from '../lib/authUi';
import { getOAuthReadiness, refreshOAuthReadiness, runOAuthProvider } from '../lib/oauthClient';
import { createNewRegistrationMarker } from '../lib/newRegistration';
import { PLAN_CHOICE_ROUTES } from '../lib/planChoiceUi';
import { deviceSecureStore, saveSession } from '../session';
import { normalizeAuthEmail, validateSignIn } from '../validation';

export default function SignIn() {
  const { expired } = useLocalSearchParams();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(
    expired ? { kind: 'warning', title: AUTH_COPY.signIn.sessionEnded, errors: [] } : null,
  );
  const [submitting, setSubmitting] = useState(false);
  const [oauthBusy, setOauthBusy] = useState(false);
  const passwordRef = useRef(null);
  const [readiness, setReadiness] = useState(() => getOAuthReadiness());

  useEffect(() => {
    let cancelled = false;
    (async () => {
      const next = await refreshOAuthReadiness();
      if (!cancelled) setReadiness(next);
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const submit = async () => {
    if (submitting || oauthBusy) return;

    const values = { email: normalizeAuthEmail(email), password };
    const errors = validateSignIn(values);
    setFieldErrors(errors);
    setMessage(null);
    if (Object.keys(errors).length > 0) return;

    setSubmitting(true);
    try {
      const result = await signIn(values);
      setPassword('');
      if (result.ok) {
        await saveSession(result.session);
        // FR-083: the first sign-in after a sign-up that had no session opens the plan choice once.
        const firstSignIn = await createNewRegistrationMarker(deviceSecureStore).consumeFor(values.email);
        router.replace(firstSignIn ? PLAN_CHOICE_ROUTES.screen : AUTH_ROUTES.home);
      } else {
        setFieldErrors(result.fieldErrors);
        setMessage({ kind: result.kind, title: result.title, errors: result.errors });
      }
    } finally {
      setSubmitting(false);
    }
  };

  const startOAuth = async (provider) => {
    if (submitting || oauthBusy) return;
    setMessage(null);
    setOauthBusy(true);
    try {
      const result = await runOAuthProvider({ provider, mode: 'sign-in' });
      if (result.ok && result.session) {
        await saveSession(result.session);
        router.replace(AUTH_ROUTES.home);
        return;
      }
      if (!result.cancelled) {
        setMessage({ kind: result.kind || 'danger', title: result.title, errors: [] });
      }
    } finally {
      setOauthBusy(false);
    }
  };

  return (
    <AuthLayout title={AUTH_COPY.signIn.title} subtitle={AUTH_COPY.signIn.subtitle} compact>
      <AuthTextField
        label="Email address"
        value={email}
        onChangeText={setEmail}
        error={fieldErrors.email}
        placeholder="you@example.com"
        keyboardType="email-address"
        autoCapitalize="none"
        autoCorrect={false}
        autoComplete="email"
        textContentType="emailAddress"
        maxLength={254}
        returnKeyType="next"
        onSubmitEditing={() => passwordRef.current?.focus()}
        editable={!submitting}
      />
      <AuthTextField
        ref={passwordRef}
        label="Password"
        value={password}
        onChangeText={setPassword}
        error={fieldErrors.password}
        placeholder="Password"
        secureTextEntry
        autoCapitalize="none"
        autoCorrect={false}
        autoComplete="current-password"
        textContentType="password"
        maxLength={72}
        returnKeyType="go"
        onSubmitEditing={submit}
        editable={!submitting}
      />

      <AuthPrimaryButton title={AUTH_COPY.signIn.submit} onPress={submit} loading={submitting} />

      <AuthOAuthButtons
        readiness={readiness}
        busy={oauthBusy || submitting}
        onGooglePress={() => startOAuth('google')}
      />
      <AuthOAuthUnavailableNote readiness={readiness} />

      <AuthErrorMessage {...message} />

      <AuthSecondaryAction
        prompt={AUTH_COPY.signIn.switchPrompt}
        actionLabel={AUTH_COPY.signIn.switchAction}
        onPress={() => router.replace(AUTH_ROUTES.signUp)}
        disabled={submitting || oauthBusy}
      />
    </AuthLayout>
  );
}
