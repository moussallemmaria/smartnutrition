import { useState } from 'react';
import { Keyboard, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import { colors, radius, ui } from '../theme';
import { calmSheet, useCalm } from './calm';

export function Section({ icon, tint, title, description, children }) {
  const calm = useCalm();
  const tileTint = tint ?? (calm ? ui.sage : colors.green);
  return (
    <View style={[styles.section, calm && c.section]}>
      <View style={styles.sectionHeader}>
        <View style={[styles.tile, calm && c.tile, { backgroundColor: tileTint }]}>
          <Text style={styles.tileEmoji}>{icon}</Text>
        </View>
        <View style={styles.sectionHeading}>
          <Text style={[styles.sectionTitle, calm && c.sectionTitle]} accessibilityRole="header">
            {title}
          </Text>
          {description ? <Text style={[styles.sectionDescription, calm && c.sectionDescription]}>{description}</Text> : null}
        </View>
      </View>
      {children}
    </View>
  );
}

export function FieldLabel({ children, optional = false }) {
  const calm = useCalm();
  return (
    <Text style={[styles.label, calm && c.label]}>
      {children}
      {optional ? <Text style={[styles.optional, calm && c.optional]}>  optional</Text> : null}
    </Text>
  );
}

export function FieldError({ message }) {
  const calm = useCalm();
  if (!message) return null;
  return (
    <Text style={[styles.error, calm && c.error]} accessibilityLiveRegion="polite">
      {message}
    </Text>
  );
}

// soft: a chosen option is soft green with a tick (the one-section profile editor, 2026-12-18).
export function Chip({ label, selected = false, onPress, onRemove, tint, disabled = false, soft = false }) {
  const calm = useCalm();
  const fill = tint ?? (calm ? ui.sage : colors.green);
  // Calm look: a chosen option is dark, like the pill toggles.
  const softSelected = soft && selected && !onRemove;
  const calmSelected = calm && selected && !onRemove && !soft;
  const content = (
    <>
      <Text
        style={[
          styles.chipText,
          calm && c.chipText,
          selected && styles.chipTextSelected,
          selected && calm && c.chipTextSelected,
          calmSelected && c.chipTextOn,
          softSelected && c.chipTextSoft,
        ]}
      >
        {softSelected ? '✓  ' : ''}
        {label}
      </Text>
      {onRemove ? <Text style={[styles.chipRemove, calm && c.chipRemove]}>×</Text> : null}
    </>
  );

  if (!onPress && !onRemove) {
    return <View style={[styles.chip, calm && c.chip, { backgroundColor: fill, borderColor: fill }]}>{content}</View>;
  }

  return (
    <Pressable
      accessibilityRole={onRemove ? 'button' : 'checkbox'}
      accessibilityState={onRemove ? undefined : { checked: selected, disabled }}
      accessibilityLabel={onRemove ? `Remove ${label}` : label}
      disabled={disabled}
      onPress={onRemove ?? onPress}
      hitSlop={4}
      style={({ pressed }) => [
        styles.chip,
        calm && c.chip,
        (selected || onRemove) && { backgroundColor: fill, borderColor: fill },
        calmSelected && c.chipOn,
        softSelected && c.chipSoft,
        pressed && styles.pressed,
      ]}
    >
      {content}
    </Pressable>
  );
}

// options: [{ value, label }]. Single mode returns a value or null (tap again to clear when allowClear).
export function ChoiceChips({
  options,
  value,
  onChange,
  multiple = false,
  allowClear = false,
  tint,
  disabled,
  dismissKeyboardOnPress = true,
  soft = false,
}) {
  const isSelected = (option) => (multiple ? value.includes(option.value) : value === option.value);
  const toggle = (option) => {
    if (dismissKeyboardOnPress) {
      Keyboard.dismiss();
    }
    if (multiple) {
      onChange(isSelected(option) ? value.filter((item) => item !== option.value) : [...value, option.value]);
    } else {
      onChange(isSelected(option) && allowClear ? null : option.value);
    }
  };

  return (
    <View style={styles.chips}>
      {options.map((option) => (
        <Chip
          key={String(option.value)}
          label={option.label}
          selected={isSelected(option)}
          onPress={() => toggle(option)}
          tint={tint}
          disabled={disabled}
          soft={soft}
        />
      ))}
    </View>
  );
}

// Single choice with long labels, shown as full-width rows.
export function OptionList({ options, value, onChange, disabled }) {
  const calm = useCalm();
  return (
    <View style={styles.options} accessibilityRole="radiogroup">
      {options.map((option) => {
        const selected = value === option.value;
        return (
          <Pressable
            key={option.value}
            accessibilityRole="radio"
            accessibilityState={{ checked: selected, disabled }}
            accessibilityLabel={option.label}
            disabled={disabled}
            onPress={() => onChange(option.value)}
            style={({ pressed }) => [
              styles.option,
              calm && c.option,
              selected && (calm ? c.optionSelected : styles.optionSelected),
              pressed && styles.pressed,
            ]}
          >
            <View style={[styles.radio, calm && c.radio, selected && (calm ? c.radioSelected : styles.radioSelected)]}>
              {selected ? <View style={[styles.radioDot, calm && c.radioDot]} /> : null}
            </View>
            <Text style={[styles.optionText, calm && c.optionText]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

// Free-text list (food dislikes, medical conditions). Duplicates are ignored case-insensitively.
export function TagInput({ label, values, onChange, placeholder, maxLength, maxCount, tint, disabled, error, hint }) {
  const [draft, setDraft] = useState('');
  const [focused, setFocused] = useState(false);
  const calm = useCalm();
  const full = values.length >= maxCount;

  const add = () => {
    const text = draft.trim();
    if (!text || full) return;
    if (!values.some((item) => item.toLowerCase() === text.toLowerCase())) {
      onChange([...values, text]);
    }
    setDraft('');
  };

  return (
    <View style={[styles.block, styles.tagBlock]}>
      <FieldLabel optional>{label}</FieldLabel>
      <View style={styles.tagRow}>
        <TextInput
          value={draft}
          onChangeText={setDraft}
          onSubmitEditing={add}
          onFocus={() => setFocused(true)}
          onBlur={() => setFocused(false)}
          placeholder={full ? `Up to ${maxCount} items` : placeholder}
          placeholderTextColor={colors.muted}
          maxLength={maxLength}
          editable={!disabled && !full}
          returnKeyType="done"
          blurOnSubmit={false}
          accessibilityLabel={label}
          style={[
            styles.input,
            calm && c.input,
            styles.tagInput,
            focused && (calm ? c.inputFocused : styles.inputFocused),
            error && (calm ? c.inputError : styles.inputError),
          ]}
        />
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`Add to ${label}`}
          disabled={disabled || full || !draft.trim()}
          onPress={add}
          style={({ pressed }) => [
            styles.addButton,
            calm && c.addButton,
            (!draft.trim() || full) && styles.addButtonDisabled,
            pressed && styles.pressed,
          ]}
        >
          <Text style={[styles.addButtonText, calm && c.addButtonText]}>Add</Text>
        </Pressable>
      </View>
      {values.length > 0 ? (
        // Only this list scrolls, and only once it is longer than the space left on the step.
        <ScrollView style={styles.tagList} contentContainerStyle={styles.chips} keyboardShouldPersistTaps="handled">
          {values.map((item) => (
            <Chip
              key={item}
              label={item}
              tint={tint}
              disabled={disabled}
              onRemove={() => onChange(values.filter((value) => value !== item))}
            />
          ))}
        </ScrollView>
      ) : null}
      {error ? <FieldError message={error} /> : hint ? <Text style={[styles.hint, calm && c.hint]}>{hint}</Text> : null}
    </View>
  );
}

export function InfoRow({ label, value }) {
  const calm = useCalm();
  return (
    <View style={[styles.infoRow, calm && c.infoRow]}>
      <Text style={[styles.infoLabel, calm && c.infoLabel]}>{label}</Text>
      <Text style={[styles.infoValue, calm && c.infoValue, !value && styles.infoEmpty, !value && calm && c.infoEmpty]}>{value || 'Not set'}</Text>
    </View>
  );
}

export function ChipList({ label, items, tint }) {
  const calm = useCalm();
  return (
    <View style={styles.block}>
      <Text style={[styles.infoLabel, calm && c.infoLabel]}>{label}</Text>
      {items.length > 0 ? (
        <View style={[styles.chips, { marginTop: 8 }]}>
          {items.map((item) => (
            <Chip key={item} label={item} tint={tint} />
          ))}
        </View>
      ) : (
        <Text style={[styles.infoValue, styles.infoEmpty, calm && c.infoEmpty, { marginTop: 4, textAlign: 'left' }]}>None</Text>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  section: {
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 18,
  },
  sectionHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    marginBottom: 16,
  },
  tile: {
    width: 44,
    height: 44,
    borderRadius: 14,
    alignItems: 'center',
    justifyContent: 'center',
  },
  tileEmoji: {
    fontSize: 20,
  },
  sectionHeading: {
    flex: 1,
  },
  sectionTitle: {
    fontSize: 17,
    fontWeight: '700',
    color: colors.text,
  },
  sectionDescription: {
    fontSize: 13,
    color: colors.muted,
    marginTop: 2,
  },
  block: {
    marginBottom: 16,
  },
  label: {
    fontSize: 13,
    fontWeight: '600',
    color: colors.text,
    marginBottom: 8,
  },
  optional: {
    fontWeight: '400',
    color: colors.muted,
  },
  error: {
    marginTop: 6,
    fontSize: 13,
    color: colors.danger,
  },
  hint: {
    marginTop: 6,
    fontSize: 13,
    color: colors.muted,
  },
  chips: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  chip: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    minHeight: 38,
    paddingHorizontal: 14,
    borderRadius: radius.pill,
    borderWidth: 1,
    borderColor: colors.inputBorder,
    backgroundColor: colors.white,
  },
  chipText: {
    fontSize: 14,
    color: colors.text,
  },
  chipTextSelected: {
    fontWeight: '700',
    color: colors.buttonText,
  },
  chipRemove: {
    fontSize: 16,
    color: colors.buttonText,
  },
  pressed: {
    opacity: 0.85,
    transform: [{ scale: 0.98 }],
  },
  options: {
    gap: 8,
  },
  option: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    minHeight: 50,
    paddingHorizontal: 14,
    paddingVertical: 10,
    borderRadius: radius.input,
    borderWidth: 1,
    borderColor: colors.inputBorder,
    backgroundColor: colors.white,
  },
  optionSelected: {
    borderColor: colors.focus,
    backgroundColor: colors.green,
  },
  radio: {
    width: 20,
    height: 20,
    borderRadius: 10,
    borderWidth: 2,
    borderColor: colors.inputBorder,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: colors.white,
  },
  radioSelected: {
    borderColor: colors.buttonText,
  },
  radioDot: {
    width: 10,
    height: 10,
    borderRadius: 5,
    backgroundColor: colors.buttonText,
  },
  optionText: {
    flex: 1,
    fontSize: 15,
    color: colors.text,
  },
  tagBlock: {
    flexShrink: 1,
  },
  tagList: {
    flexGrow: 0,
    flexShrink: 1,
    marginTop: 10,
  },
  tagRow: {
    flexDirection: 'row',
    gap: 8,
  },
  input: {
    minHeight: 50,
    borderRadius: radius.input,
    borderWidth: 1,
    borderColor: colors.inputBorder,
    backgroundColor: colors.white,
    paddingHorizontal: 16,
    fontSize: 16,
    color: colors.text,
  },
  tagInput: {
    flex: 1,
  },
  inputFocused: {
    borderColor: colors.focus,
    borderWidth: 2,
  },
  inputError: {
    borderColor: colors.danger,
  },
  addButton: {
    minHeight: 50,
    paddingHorizontal: 18,
    borderRadius: radius.input,
    backgroundColor: colors.green,
    alignItems: 'center',
    justifyContent: 'center',
  },
  addButtonDisabled: {
    opacity: 0.5,
  },
  addButtonText: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.buttonText,
  },
  infoRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'flex-start',
    gap: 16,
    paddingVertical: 10,
    borderBottomWidth: 1,
    borderBottomColor: colors.border,
  },
  infoLabel: {
    fontSize: 14,
    color: colors.muted,
  },
  infoValue: {
    flexShrink: 1,
    fontSize: 15,
    fontWeight: '600',
    color: colors.text,
    textAlign: 'right',
  },
  infoEmpty: {
    fontWeight: '400',
    color: colors.muted,
  },
});

// Inside the app (modern ScreenShell / StepShell): calm tiles look.
const c = calmSheet({
  section: { backgroundColor: ui.card, borderRadius: 20, borderColor: ui.line, padding: 16 },
  tile: { width: 40, height: 40, borderRadius: 12 },
  sectionTitle: { fontSize: 17, fontWeight: '700', color: ui.ink },
  sectionDescription: { fontSize: 13, color: ui.muted },
  label: { fontSize: 13, fontWeight: '500', color: ui.inkSoft },
  optional: { fontSize: 13, fontWeight: '400', color: ui.faint },
  error: { fontSize: 13, color: ui.alertInk },
  hint: { fontSize: 13, color: ui.muted },
  chip: { minHeight: 36, borderColor: ui.lineStrong, backgroundColor: ui.card },
  chipOn: { backgroundColor: ui.ink, borderColor: ui.ink },
  chipText: { fontSize: 13, fontWeight: '500', color: ui.ink },
  chipTextSelected: { fontSize: 13, fontWeight: '600', color: ui.ink },
  chipTextOn: { color: ui.card },
  chipSoft: { backgroundColor: ui.sage, borderColor: ui.sageTrack },
  chipTextSoft: { color: ui.sageInk, fontWeight: '600' },
  chipRemove: { fontSize: 16, color: ui.ink },
  option: { borderRadius: 16, borderColor: ui.line, backgroundColor: ui.card },
  optionSelected: { borderColor: ui.sageInk, backgroundColor: ui.sage },
  radio: { borderWidth: 1.5, borderColor: ui.lineStrong },
  radioSelected: { borderColor: ui.ink },
  radioDot: { backgroundColor: ui.ink },
  optionText: { fontSize: 14, color: ui.ink },
  input: { borderRadius: 14, borderColor: ui.lineStrong, fontSize: 15, color: ui.ink, fontWeight: '400' },
  inputFocused: { borderColor: ui.ink, borderWidth: 1.5 },
  inputError: { borderColor: ui.alertInk },
  addButton: { borderRadius: 999, backgroundColor: ui.ink },
  addButtonText: { fontSize: 14, fontWeight: '600', color: ui.card },
  infoRow: { borderBottomColor: ui.line },
  infoLabel: { fontSize: 13, color: ui.muted },
  infoValue: { fontSize: 14, fontWeight: '600', color: ui.ink },
  infoEmpty: { fontWeight: '400', color: ui.faint },
});
