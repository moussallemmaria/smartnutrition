import Ionicons from '@expo/vector-icons/Ionicons';
import { router } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { Animated, Modal, Pressable, ScrollView, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { MENU_SECTIONS } from '../lib/homeToday';
import { font, ui, uiRadius } from '../theme';
import { TONES } from './modern';

// Slide-in menu from the left with every feature, grouped. Opened from Home's ☰ button.
export function SideMenu({ visible, onClose, name }) {
  const { width } = useWindowDimensions();
  const panelWidth = Math.min(320, Math.round(width * 0.84));
  const slide = useRef(new Animated.Value(0)).current;
  const [mounted, setMounted] = useState(visible);

  useEffect(() => {
    if (visible) setMounted(true);
    Animated.timing(slide, { toValue: visible ? 1 : 0, duration: 220, useNativeDriver: true }).start(({ finished }) => {
      if (finished && !visible) setMounted(false);
    });
  }, [visible, slide]);

  const open = (href) => {
    onClose();
    router.push(href);
  };

  if (!mounted) return null;

  return (
    <Modal visible transparent animationType="none" onRequestClose={onClose} statusBarTranslucent>
      <Animated.View style={[styles.backdrop, { opacity: slide }]}>
        <Pressable style={StyleSheet.absoluteFill} onPress={onClose} accessibilityLabel="Close menu" />
      </Animated.View>
      <Animated.View
        accessibilityViewIsModal
        style={[
          styles.panel,
          {
            width: panelWidth,
            transform: [{ translateX: slide.interpolate({ inputRange: [0, 1], outputRange: [-panelWidth, 0] }) }],
          },
        ]}
      >
        <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
          <View style={styles.head}>
            <View style={styles.headText}>
              <Text style={styles.hello}>{name ? `Hi ${name}` : 'Menu'}</Text>
              <Text style={styles.brand}>SmartNutrition</Text>
            </View>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel="Close menu"
              onPress={onClose}
              hitSlop={8}
              style={({ pressed }) => [styles.close, pressed && { opacity: 0.7 }]}
            >
              <Ionicons name="close" size={20} color={ui.ink} />
            </Pressable>
          </View>

          <ScrollView contentContainerStyle={styles.list} showsVerticalScrollIndicator={false}>
            {MENU_SECTIONS.map((section) => (
              <View key={section.key} style={styles.section}>
                <Text style={styles.sectionTitle}>{section.title}</Text>
                {section.links.map((link) => {
                  const tone = TONES[link.tone] ?? TONES.white;
                  return (
                    <Pressable
                      key={link.key}
                      accessibilityRole="button"
                      accessibilityLabel={link.label}
                      onPress={() => open(link.href)}
                      style={({ pressed }) => [styles.item, pressed && styles.itemPressed]}
                    >
                      <View style={[styles.itemIcon, { backgroundColor: tone.bg }]}>
                        <Ionicons name={link.iconName} size={18} color={tone.ink} />
                      </View>
                      <Text style={styles.itemLabel}>{link.label}</Text>
                      <Ionicons name="chevron-forward" size={16} color={ui.faint} />
                    </Pressable>
                  );
                })}
              </View>
            ))}
          </ScrollView>
        </SafeAreaView>
      </Animated.View>
    </Modal>
  );
}

const styles = StyleSheet.create({
  backdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.35)' },
  panel: {
    position: 'absolute',
    top: 0,
    bottom: 0,
    left: 0,
    backgroundColor: ui.page,
    borderTopRightRadius: 24,
    borderBottomRightRadius: 24,
    shadowColor: '#000',
    shadowOpacity: 0.15,
    shadowRadius: 16,
    shadowOffset: { width: 4, height: 0 },
    elevation: 8,
  },
  safe: { flex: 1 },
  head: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingHorizontal: 18, paddingTop: 12, paddingBottom: 8 },
  headText: { flex: 1 },
  hello: { fontFamily: font.heavy, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  brand: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  close: {
    width: 36,
    height: 36,
    borderRadius: 18,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    alignItems: 'center',
    justifyContent: 'center',
  },
  list: { paddingHorizontal: 12, paddingBottom: 24, gap: 14 },
  section: { gap: 2 },
  sectionTitle: {
    fontFamily: font.semibold,
    fontSize: 11,
    color: ui.faint,
    letterSpacing: 0.6,
    textTransform: 'uppercase',
    paddingHorizontal: 8,
    paddingTop: 6,
    paddingBottom: 4,
  },
  item: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    paddingVertical: 9,
    paddingHorizontal: 8,
    borderRadius: uiRadius.row,
  },
  itemPressed: { backgroundColor: ui.line },
  itemIcon: { width: 34, height: 34, borderRadius: 10, alignItems: 'center', justifyContent: 'center' },
  itemLabel: { flex: 1, fontFamily: font.medium, fontSize: 15, color: ui.ink },
});
