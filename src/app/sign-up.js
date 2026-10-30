import { router } from 'expo-router';
import { useRef, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { signUp } from '../api/auth';
import { AuthShell } from '../components/AuthShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../components/ui';
import { saveSession } from '../session';
import { colors } from '../theme';
import { validateSignUp } from '../validation';

export default function SignUp() {
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [submitting, setSubmitting] = useState(false);
  const [completed, setCompleted] = useState(null);
  const emailRef = useRef(null);
  const passwordRef = useRef(null);
  const confirmRef = useRef(null);

  const submit = async () => {
    if (submitting) return;

    const values = { fullName: fullName.trim(), email: email.trim(), password, confirmPassword };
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
    return (
      <AuthShell
        title={completed.requiresEmailConfirmation ? 'Check your inbox' : 'Account created'}
        subtitle="Thanks for joining SmartNutrition"
      >
        <MessageBox {...message} />
        <View style={styles.after}>
          {completed.session ? (
            <PrimaryButton title="Set up your profile" onPress={() => router.replace('/profile/edit')} />
          ) : (
            <GhostButton title="Go to sign in" onPress={() => router.replace('/sign-in')} />
          )}
        </View>
      </AuthShell>
    );
  }

  return (
    <AuthShell title="Create an account" subtitle="Join SmartNutrition and start your journey">
      <Field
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
      <Field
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
      <Field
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
      <Field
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

      <PrimaryButton title="Create account" onPress={submit} loading={submitting} />

      <MessageBox {...message} />

      <View style={styles.switchRow}>
        <Text style={styles.switchText}>Already with us? </Text>
        <Pressable onPress={() => router.replace('/sign-in')} accessibilityRole="link" disabled={submitting}>
          <Text style={styles.switchLink}>Sign in</Text>
        </Pressable>
      </View>
    </AuthShell>
  );
}

const styles = StyleSheet.create({
  after: {
    marginTop: 20,
  },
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
