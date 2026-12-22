import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getAdminOverview } from '../../api/admin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { ADMIN_MESSAGES, formatDate, overviewSections } from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

// FR-077 Part 7A: the System Administrator platform overview (counts only, read only). The server accepts only the
// stored Admin role.
export default function AdminOverviewScreen() {
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getAdminOverview(session.accessToken);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const overview = data.value;
  const forbidden = data.error?.forbidden;

  return (
    <ScreenShell title="Platform overview" onBack={back}>
      <Text style={styles.lead}>Counts across the platform. No personal or health information is shown here.</Text>
      {forbidden ? <MessageBox kind="warning" title={ADMIN_MESSAGES.forbidden} /> : null}
      {data.loading && !overview ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading the overview" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || ADMIN_MESSAGES.overviewFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {overview?.generatedAt ? <Text style={styles.subhead}>Updated {formatDate(overview.generatedAt)}</Text> : null}
      {overviewSections(overview).map((section) => (
        <View key={section.title} style={styles.card} accessible accessibilityLabel={`${section.title}: ${section.total}`}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{section.title}</Text>
            <Text style={styles.total}>{section.total}</Text>
          </View>
          {section.rows.map(([label, value]) => (
            <View key={label} style={styles.line}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
        </View>
      ))}
      {overview ? <GhostButton title="Open the user directory" onPress={() => router.push('/admin/users')} /> : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  total: { fontSize: 18, fontWeight: '700', color: colors.text },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 1, fontSize: 14, color: colors.text },
  lineValue: { fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
});
