import Ionicons from '@expo/vector-icons/Ionicons';
import { router } from 'expo-router';
import { StyleSheet, Text, View } from 'react-native';
import { displayFirstName, formatToday } from '../lib/homeToday';
import { font, ui } from '../theme';
import { IconBadge, Tile } from './modern';
import { ScreenShell } from './ScreenShell';

/**
 * FR-075 minimal System Administrator Home (not the full FR-077 administration area). Shown only after the server
 * has accepted the stored Admin role. It offers the platform fee screens, the FR-076 dietitian application review
 * and Profile.
 */
export function SystemAdminHome({ session }) {
  const name = session?.user?.fullName || session?.user?.FullName || null;
  const firstName = displayFirstName(name);
  return (
    <ScreenShell variant="modern">
      <View style={styles.hero}>
        <Text style={styles.date}>{formatToday()}</Text>
        <Text style={styles.title} accessibilityRole="header">
          {firstName ? `Hi ${firstName}` : 'Welcome back'}
        </Text>
        <Text style={styles.subtitle}>System administrator workspace.</Text>
      </View>
      <EntryTile
        iconName="card-outline"
        tone="sand"
        title="Platform fees"
        body="Set the monthly clinic fee, review every clinic’s fees and waive a due fee."
        onPress={() => router.push('/admin/platform-fees')}
      />
      <EntryTile
        iconName="medkit-outline"
        tone="sage"
        title="Dietitian applications"
        body="Review people who registered as dietitians: Approve & Verify, or reject with a reason."
        onPress={() => router.push('/admin/dietitian-applications')}
      />
      <EntryTile
        iconName="person-outline"
        tone="white"
        title="Profile"
        body="Account details and sign-in methods."
        onPress={() => router.push('/profile')}
      />
    </ScreenShell>
  );
}

function EntryTile({ iconName, tone, title, body, onPress }) {
  return (
    <Tile tone={tone} style={styles.entry} onPress={onPress} accessibilityLabel={`Open ${title}`}>
      <View style={styles.entryRow}>
        <IconBadge iconName={iconName} tone="white" />
        <View style={styles.entryText}>
          <Text style={styles.entryTitle}>{title}</Text>
          <Text style={styles.body}>{body}</Text>
        </View>
        <Ionicons name="chevron-forward" size={18} color={ui.muted} />
      </View>
    </Tile>
  );
}

const styles = StyleSheet.create({
  hero: { gap: 6, paddingTop: 4, paddingBottom: 8 },
  date: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  title: { fontFamily: font.heavy, fontSize: 30, color: ui.ink, letterSpacing: -0.8, lineHeight: 36 },
  subtitle: { fontFamily: font.regular, fontSize: 14, color: ui.muted },
  entry: { marginBottom: 10 },
  entryRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  entryText: { flex: 1, gap: 2 },
  entryTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  body: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.muted },
});
