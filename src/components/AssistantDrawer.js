import { useEffect, useRef } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Animated, Modal, Pressable, ScrollView, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { historyEntries } from '../lib/assistantUi';
import { colors, font, ui } from '../theme';

/**
 * FR-023 Assistant side menu. Slides in from the right; tap outside or the close button to dismiss.
 * It only calls the handlers it is given (New chat, open a past chat, ask an idea): the screen keeps the
 * existing conversation APIs and send path, so usage limits and refusals behave exactly as before.
 */
export function AssistantDrawer({
  open,
  onClose,
  onNewChat,
  onOpenConversation,
  onAskIdea,
  conversations,
  currentId,
  loading,
  ideas,
  disabled,
}) {
  const insets = useSafeAreaInsets();
  const { width } = useWindowDimensions();
  const panelWidth = Math.min(290, Math.round(width * 0.75));
  const slide = useRef(new Animated.Value(panelWidth)).current;

  useEffect(() => {
    if (open) {
      slide.setValue(panelWidth);
      Animated.timing(slide, { toValue: 0, duration: 220, useNativeDriver: true }).start();
    }
  }, [open, panelWidth, slide]);

  const entries = historyEntries(conversations, currentId);

  return (
    <Modal visible={open} transparent animationType="fade" statusBarTranslucent navigationBarTranslucent onRequestClose={onClose}>
      <View style={styles.root}>
        <Pressable style={styles.backdrop} onPress={onClose} accessibilityRole="button" accessibilityLabel="Close menu" />
        <Animated.View style={[styles.panel, { width: panelWidth, transform: [{ translateX: slide }] }]}>
          {/* Branded header (dark sage), with New chat inside it. */}
          <View style={[styles.header, { paddingTop: insets.top + 12 }]}>
            <View style={styles.brandRow}>
              <View style={styles.brandMark}>
                <Ionicons name="sparkles" size={16} color={ui.sageInk} />
              </View>
              <View style={styles.grow}>
                <Text style={styles.brandTitle}>SmartNutrition AI</Text>
                <Text style={styles.brandSub}>Your nutrition companion</Text>
              </View>
              <Pressable accessibilityRole="button" accessibilityLabel="Close" onPress={onClose} hitSlop={8} style={styles.close}>
                <Ionicons name="close" size={18} color={ui.ink} />
              </Pressable>
            </View>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel="New chat"
              disabled={disabled}
              onPress={onNewChat}
              style={({ pressed }) => [styles.newChat, disabled && styles.off, pressed && styles.pressed]}
            >
              <Ionicons name="add" size={17} color={ui.ink} />
              <Text style={styles.newChatText}>New chat</Text>
            </Pressable>
          </View>

          {/* Chat history scrolls; the ideas below stay anchored at the bottom. */}
          <ScrollView style={styles.scroll} contentContainerStyle={styles.scrollBody}>
            <View style={styles.sectionRow}>
              <Ionicons name="time-outline" size={14} color={ui.muted} />
              <Text style={styles.section}>Chat history</Text>
            </View>
            {loading ? (
              <ActivityIndicator color={ui.sageInk} style={styles.loading} />
            ) : entries.length === 0 ? (
              <Text style={styles.empty}>No earlier chats yet.</Text>
            ) : (
              entries.map((entry) => (
                <Pressable
                  key={entry.conversationId}
                  accessibilityRole="button"
                  accessibilityLabel={`Open chat: ${entry.title}`}
                  disabled={disabled}
                  onPress={() => onOpenConversation(entry.conversationId)}
                  style={({ pressed }) => [styles.history, entry.current && styles.historyCurrent, pressed && styles.pressed]}
                >
                  <Ionicons name={entry.current ? 'chatbubble-ellipses' : 'chatbubble-ellipses-outline'} size={15} color={ui.sageInk} />
                  <View style={styles.grow}>
                    <Text style={styles.historyTitle} numberOfLines={1}>{entry.title}</Text>
                    <Text style={styles.historyMeta}>{entry.current ? `Current · ${entry.meta}` : entry.meta}</Text>
                  </View>
                </Pressable>
              ))
            )}
          </ScrollView>

          {/* Bottom: soft pink inspiration panel. Each idea goes through the screen's normal send(). */}
          <View style={[styles.ideasPanel, { paddingBottom: insets.bottom + 12 }]}>
            <View style={styles.sectionRow}>
              <Ionicons name="bulb-outline" size={14} color={ui.ink} />
              <Text style={styles.ideasTitle}>Need inspiration?</Text>
            </View>
            <View style={styles.ideas}>
              {ideas.map((idea) => (
                <Pressable
                  key={idea}
                  accessibilityRole="button"
                  accessibilityLabel={`Ask: ${idea}`}
                  disabled={disabled}
                  onPress={() => onAskIdea(idea)}
                  style={({ pressed }) => [styles.idea, disabled && styles.off, pressed && styles.pressed]}
                >
                  <Text style={styles.ideaText}>{idea}</Text>
                </Pressable>
              ))}
            </View>
          </View>
        </Animated.View>
      </View>
    </Modal>
  );
}

const styles = StyleSheet.create({
  root: { flex: 1, flexDirection: 'row', justifyContent: 'flex-end' },
  backdrop: { ...StyleSheet.absoluteFillObject, backgroundColor: 'rgba(37,37,37,0.55)' },
  panel: {
    height: '100%',
    backgroundColor: ui.card,
    borderTopLeftRadius: 22,
    borderBottomLeftRadius: 22,
    overflow: 'hidden',
  },
  header: { backgroundColor: ui.sage, paddingHorizontal: 14, paddingBottom: 14, gap: 12 },
  brandRow: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  brandMark: { width: 32, height: 32, borderRadius: 16, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  brandTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  brandSub: { fontFamily: font.regular, fontSize: 11, color: ui.ink, opacity: 0.75 },
  close: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  newChat: {
    minHeight: 36,
    borderRadius: 18,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 6,
    backgroundColor: colors.pink,
  },
  newChatText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  scroll: { flex: 1 },
  scrollBody: { gap: 6, padding: 14 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', gap: 6, marginBottom: 2 },
  section: { fontFamily: font.semibold, fontSize: 12, color: ui.muted },
  loading: { marginVertical: 8 },
  empty: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  history: { flexDirection: 'row', alignItems: 'center', gap: 8, paddingVertical: 7, paddingHorizontal: 10, borderRadius: 12, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  historyCurrent: { backgroundColor: ui.sage, borderColor: ui.sage },
  grow: { flex: 1, minWidth: 0 },
  historyTitle: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  historyMeta: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  ideasPanel: { backgroundColor: ui.card, borderTopWidth: StyleSheet.hairlineWidth, borderTopColor: ui.line, paddingHorizontal: 14, paddingTop: 12, gap: 8 },
  ideasTitle: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  ideas: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  idea: { paddingVertical: 6, paddingHorizontal: 10, borderRadius: 14, backgroundColor: ui.blush },
  ideaText: { fontFamily: font.medium, fontSize: 12, lineHeight: 16, color: ui.ink },
  off: { opacity: 0.5 },
  pressed: { opacity: 0.8 },
});
