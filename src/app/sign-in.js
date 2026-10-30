import { router, useLocalSearchParams } from 'expo-router';
import { useRef, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { signIn } from '../api/auth';
import { AuthShell } from '../components/AuthShell';
import { Field, MessageBox, PrimaryButton } from '../components/ui';
import { saveSession } from '../session';
import { colors } from '../theme';
import { validateSignIn } from '../validation';

export default function SignIn() {
  const { expired } = useLocalSearchParams();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(
    expired ? { kind: 'warning', title: 'Your session has ended. Sign in again.', errors: [] } : null,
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
        router.replace('/profile');
      } else {
        setFieldErrors(result.fieldErrors);
        setMessage({ kind: result.kind, title: result.title, errors: result.errors });
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <AuthShell title="Welcome back!" subtitle="Sign in to continue your journey">
      <Field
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
      <Field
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

      <PrimaryButton title="Sign in" onPress={submit} loading={submitting} />

      <MessageBox {...message} />

      <View style={styles.switchRow}>
        <Text style={styles.switchText}>New here? </Text>
        <Pressable onPress={() => router.replace('/sign-up')} accessibilityRole="link" disabled={submitting}>
          <Text style={styles.switchLink}>Create an account</Text>
        </Pressable>
      </View>
    </AuthShell>
  );
}

const styles = StyleSheet.create({
  switchRow: {
    flexDirection: 'row',
    justifyContent: 'center',
    marginTop: 20,
  },
  switchText: {
    fontSize: 14,
    color: colors.muted,
  },
  switchLink: {
    fontSize: 14,
    fontWeight: '700',
    color: colors.buttonText,
    textDecorationLine: 'underline',
  },
});
