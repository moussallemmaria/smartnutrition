import { router } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { signUp } from '../api/auth';
import {
  AuthErrorMessage,
  AuthLayout,
  AuthPrimaryButton,
  AuthSecondaryAction,
  AuthTextField,
} from '../components/AuthLayout';
import { AuthOAuthButtons, AuthOAuthUnavailableNote } from '../components/AuthOAuthButtons';
import { AUTH_COLORS, AUTH_COPY, AUTH_FONTS, AUTH_ROUTES } from '../lib/authUi';
import { getOAuthReadiness, refreshOAuthReadiness, runOAuthProvider } from '../lib/oauthClient';
import { createNewRegistrationMarker } from '../lib/newRegistration';
import { planOfferAfterSignUp } from '../lib/planChoiceUi';
import { deviceSecureStore, saveSession } from '../session';
import { normalizeAuthEmail, validateSignUp } from '../validation';

export default function SignUp() {
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [submitting, setSubmitting] = useState(false);
  const [oauthBusy, setOauthBusy] = useState(false);
  const [completed, setCompleted] = useState(null);
  const emailRef = useRef(null);
  const passwordRef = useRef(null);
  const confirmRef = useRef(null);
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

  const submit = async () => {
    if (submitting || oauthBusy) return;

    const values = {
      fullName: fullName.trim(),
      email: normalizeAuthEmail(email),
      password,
      confirmPassword,
    };
    const errors = validateSignUp(values);
    setFieldErrors(errors);
    setMessage(null);
    if (Object.keys(errors).length > 0) return;

    setSubmitting(true);
    try {
      const result = await signUp(values);
      setPassword('');
      setConfirmPassword('');
      if (result.ok) {
        if (result.session) await saveSession(result.session);
        // FR-083: no session yet (202, email confirmation). Remember the new registration so the first
        // sign-in with this email offers the plan choice. With a session the completion screen offers it now.
        else await createNewRegistrationMarker(deviceSecureStore).remember(values.email);
        setCompleted(result);
        setMessage({ kind: 'success', title: result.title, errors: [] });
      } else {
        setFieldErrors(result.fieldErrors);
        setMessage({ kind: result.kind, title: result.title, errors: result.errors });
      }
    } finally {
      setSubmitting(false);
    }
  };

  if (completed) {
    const offer = planOfferAfterSignUp(completed);
    return (
      <AuthLayout
        title={
          completed.requiresEmailConfirmation
            ? AUTH_COPY.success.confirmEmailTitle
            : AUTH_COPY.success.confirmedTitle
        }
        subtitle={AUTH_COPY.success.thanks}
      >
        <AuthErrorMessage {...message} />
        {completed.requiresEmailConfirmation ? (
          <Text style={styles.confirmBody}>{AUTH_COPY.success.confirmEmailBody}</Text>
        ) : null}
        {/* FR-083 (proposed) D11 / C5: the optional Premium offer after the account is created. */}
        {offer.kind === 'info' ? <Text style={styles.confirmBody}>{offer.note}</Text> : null}
        <View style={styles.after}>
          {offer.kind === 'choose' ? (
            <AuthPrimaryButton title={offer.primary.title} onPress={() => router.replace(offer.primary.route)} />
          ) : (
            <AuthPrimaryButton
              title={AUTH_COPY.success.goSignIn}
              onPress={() => router.replace(AUTH_ROUTES.signIn)}
            />
          )}
        </View>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout title={AUTH_COPY.signUp.title} subtitle={AUTH_COPY.signUp.subtitle}>
      <AuthTextField
        label="Full name"
        value={fullName}
        onChangeText={setFullName}
        error={fieldErrors.fullName}
        placeholder="Your name"
        autoCapitalize="words"
        autoComplete="name"
        textContentType="name"
        maxLength={120}
        returnKeyType="next"
        onSubmitEditing={() => emailRef.current?.focus()}
        editable={!submitting}
      />
      <AuthTextField
        ref={emailRef}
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
        hint="At least 8 characters."
        placeholder="At least 8 characters"
        secureTextEntry
        autoCapitalize="none"
        autoCorrect={false}
        autoComplete="new-password"
        textContentType="newPassword"
        maxLength={72}
        returnKeyType="next"
        onSubmitEditing={() => confirmRef.current?.focus()}
        editable={!submitting}
      />
      <AuthTextField
        ref={confirmRef}
        label="Confirm password"
        value={confirmPassword}
        onChangeText={setConfirmPassword}
        error={fieldErrors.confirmPassword}
        placeholder="Repeat password"
        secureTextEntry
        autoCapitalize="none"
        autoCorrect={false}
        autoComplete="new-password"
        textContentType="newPassword"
        maxLength={72}
        returnKeyType="go"
        onSubmitEditing={submit}
        editable={!submitting}
      />

      <AuthPrimaryButton title={AUTH_COPY.signUp.submit} onPress={submit} loading={submitting} />

      <AuthOAuthButtons
        readiness={readiness}
        busy={oauthBusy || submitting}
        onGooglePress={() => startOAuth('google')}
      />
      <AuthOAuthUnavailableNote readiness={readiness} />

      <AuthErrorMessage {...message} />

      <AuthSecondaryAction
        prompt="Are you a dietitian?"
        actionLabel="Register as a Dietitian"
        onPress={() => router.push('/dietitian-application/register')}
        disabled={submitting || oauthBusy}
      />

      <AuthSecondaryAction
        prompt={AUTH_COPY.signUp.switchPrompt}
        actionLabel={AUTH_COPY.signUp.switchAction}
        onPress={() => router.replace(AUTH_ROUTES.signIn)}
        disabled={submitting || oauthBusy}
      />
    </AuthLayout>
  );
}

const styles = StyleSheet.create({
  after: {
    marginTop: 20,
  },
  confirmBody: {
    marginTop: 12,
    fontSize: 14,
    lineHeight: 21,
    fontFamily: AUTH_FONTS.regular,
    color: AUTH_COLORS.muted,
    textAlign: 'center',
  },
});
