import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getAccountStatus } from '../api/accountStatus';
import { ScreenShell } from '../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../components/ui';
import { accountStatusView } from '../lib/accountSuspension';
import { clearSession, loadSession, signOutSession } from '../session';
import { colors, radius } from '../theme';

/**
 * FR-077 Part 6C2A: shown when the server refuses a request because this account is suspended. The screen asks the
 * server for the account's own status (GET /api/account/status) and shows only what it confirms: Suspended with its
 * date, Active (for example after reactivation), or that the status could not be checked. Who suspended the account
 * is never requested or shown.
 */
export default function AccountSuspendedScreen() {
  const [state, setState] = useState({ loading: true, view: null });
  const generation = useRef(0);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true }));
    const session = await loadSession();
    if (!session) {
      router.replace('/sign-in?expired=1');
      return;
    }
    const status = await getAccountStatus(session.accessToken);
    if (run !== generation.current) return;
    if (status.state === 'signedOut') {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    setState({ loading: false, view: accountStatusView(status) });
  }, []);

  useFocusEffect(
    useCallback(() => {
      load();
      return () => {
        generation.current += 1;
      };
    }, [load]),
  );

  const signOut = async () => {
    await signOutSession();
    router.replace('/welcome');
  };

  const view = state.view;
  return (
    <ScreenShell title="Account status">
      {state.loading && !view ? <ActivityIndicator color={colors.text} accessibilityLabel="Checking your account status" /> : null}

      {view?.key === 'suspended' ? (
        <View style={[styles.card, styles.cardHighlighted]} accessible accessibilityLabel={`${view.title}. ${view.statusLabel}. ${view.body} ${view.guidance}`}>
          <Text style={styles.statusTitle} accessibilityRole="header">{view.title}</Text>
          <Text style={styles.status}>{view.statusLabel}</Text>
          <Text style={styles.detail}>{view.body}</Text>
          <Text style={styles.detail}>{view.guidance}</Text>
        </View>
      ) : null}

      {view && view.key !== 'suspended' && view.title ? <MessageBox kind={view.kind} title={view.title} errors={view.body ? [view.body] : []} /> : null}

      {view?.canContinue ? <PrimaryButton title="Continue" onPress={() => router.replace('/home')} /> : null}
      {view && !view.canContinue ? <GhostButton title="Check again" onPress={load} disabled={state.loading} /> : null}
      {view && !view.canContinue ? <GhostButton title="Sign out" onPress={signOut} /> : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  statusTitle: { fontSize: 18, fontWeight: '700', color: colors.text },
  status: { fontSize: 14, fontWeight: '700', color: colors.text },
  detail: { fontSize: 14, lineHeight: 20, color: colors.muted },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  cardHighlighted: { borderColor: colors.focus },
});
