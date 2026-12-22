import Ionicons from '@expo/vector-icons/Ionicons';
import { router } from 'expo-router';
import { StyleSheet, Text, View } from 'react-native';
import { displayFirstName, formatToday } from '../lib/homeToday';
import { font, ui } from '../theme';
import { IconBadge, Tile } from './modern';
import { ScreenShell } from './ScreenShell';

/**
 * FR-075 System Administrator Home. Shown only after the server has accepted the stored Admin role. It offers the
 * FR-077 platform overview, user directory and clinics, the platform fee screens, the FR-076 dietitian
 * application review and Profile.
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
        iconName="stats-chart-outline"
        tone="white"
        title="Platform overview"
        body="Counts of users, dietitians, clinics, appointments, payments, fees and notifications."
        onPress={() => router.push('/admin/overview')}
      />
      <EntryTile
        iconName="people-outline"
        tone="sage"
        title="Users"
        body="Search every account and filter by role or account status."
        onPress={() => router.push('/admin/users')}
      />
      <EntryTile
        iconName="business-outline"
        tone="white"
        title="Clinics"
        body="Every platform clinic and its manager. Create a clinic."
        onPress={() => router.push('/admin/clinics')}
      />
      <EntryTile
        iconName="restaurant-outline"
        tone="sage"
        title="Restaurants"
        body="Search the restaurant catalog, add or edit restaurants, and retire or reactivate them."
        onPress={() => router.push('/admin/restaurants')}
      />
      <EntryTile
        iconName="fast-food-outline"
        tone="white"
        title="Dishes"
        body="Search restaurant dishes, add or edit their nutrition, price and allergens, and retire or reactivate them."
        onPress={() => router.push('/admin/dishes')}
      />
      <EntryTile
        iconName="nutrition-outline"
        tone="sage"
        title="Foods"
        body="Add, edit, retire or reactivate foods, their nutrition per 100 g and their allergens."
        onPress={() => router.push('/admin/foods')}
      />
      <EntryTile
        iconName="book-outline"
        tone="white"
        title="Meals and recipes"
        body="Add, edit, retire or reactivate meals and recipes, with their ingredients, dietary preferences and cuisines."
        onPress={() => router.push('/admin/meals')}
      />
      <EntryTile
        iconName="sparkles-outline"
        tone="sand"
        title="AI settings"
        body="Turn the AI Assistant and Food Photo Analysis on or off and choose their model and timeout."
        onPress={() => router.push('/admin/ai-settings')}
      />
      <EntryTile
        iconName="document-text-outline"
        tone="white"
        title="Audit log"
        body="See every administrative change: who made it, when, and what it affected. Read-only."
        onPress={() => router.push('/admin/audit-log')}
      />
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
        iconName="shield-checkmark-outline"
        tone="white"
        title="Dietitian verification"
        body="Review dietitian accounts and verify or reject Pending ones. Only Verified dietitians can be booked."
        onPress={() => router.push('/admin/dietitian-verification')}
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
