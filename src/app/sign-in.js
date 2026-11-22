import { router, useLocalSearchParams } from 'expo-router';
import { useRef, useState } from 'react';
import { signIn } from '../api/auth';
import {
  AuthErrorMessage,
  AuthLayout,
  AuthPrimaryButton,
  AuthSecondaryAction,
  AuthTextField,
} from '../components/AuthLayout';
import { AUTH_COPY, AUTH_ROUTES } from '../lib/authUi';
import { saveSession } from '../session';
import { validateSignIn } from '../validation';

export default function SignIn() {
  const { expired } = useLocalSearchParams();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(
    expired ? { kind: 'warning', title: AUTH_COPY.signIn.sessionEnded, errors: [] } : null,
  );
  const [submitting, setSubmitting] = useState(false);
  const passwordRef = useRef(null);

  const submit = async () => {
    if (submitting) return;

    const values = { email: email.trim(), password };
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
        router.replace(AUTH_ROUTES.home);
      } else {
        setFieldErrors(result.fieldErrors);
        setMessage({ kind: result.kind, title: result.title, errors: result.errors });
      }
    } finally {
      setSubmitting(false);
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

      <AuthErrorMessage {...message} />

      <AuthSecondaryAction
        prompt={AUTH_COPY.signIn.switchPrompt}
        actionLabel={AUTH_COPY.signIn.switchAction}
        onPress={() => router.replace(AUTH_ROUTES.signUp)}
        disabled={submitting}
      />
    </AuthLayout>
  );
}
