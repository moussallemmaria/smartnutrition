import { useState } from 'react';
import { Keyboard, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import { colors, radius } from '../theme';

export function Section({ icon, tint = colors.green, title, description, children }) {
  return (
    <View style={styles.section}>
      <View style={styles.sectionHeader}>
        <View style={[styles.tile, { backgroundColor: tint }]}>
          <Text style={styles.tileEmoji}>{icon}</Text>
        </View>
        <View style={styles.sectionHeading}>
          <Text style={styles.sectionTitle} accessibilityRole="header">
            {title}
          </Text>
          {description ? <Text style={styles.sectionDescription}>{description}</Text> : null}
        </View>
      </View>
      {children}
    </View>
  );
}

export function FieldLabel({ children, optional = false }) {
  return (
    <Text style={styles.label}>
      {children}
      {optional ? <Text style={styles.optional}>  optional</Text> : null}
    </Text>
  );
}

export function FieldError({ message }) {
  if (!message) return null;
  return (
    <Text style={styles.error} accessibilityLiveRegion="polite">
      {message}
    </Text>
  );
}

export function Chip({ label, selected = false, onPress, onRemove, tint = colors.green, disabled = false }) {
  const content = (
    <>
      <Text style={[styles.chipText, selected && styles.chipTextSelected]}>{label}</Text>
      {onRemove ? <Text style={styles.chipRemove}>×</Text> : null}
    </>
  );

  if (!onPress && !onRemove) {
    return <View style={[styles.chip, { backgroundColor: tint, borderColor: tint }]}>{content}</View>;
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
        (selected || onRemove) && { backgroundColor: tint, borderColor: tint },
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
        />
      ))}
    </View>
  );
}

// Single choice with long labels, shown as full-width rows.
export function OptionList({ options, value, onChange, disabled }) {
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
            style={({ pressed }) => [styles.option, selected && styles.optionSelected, pressed && styles.pressed]}
          >
            <View style={[styles.radio, selected && styles.radioSelected]}>
              {selected ? <View style={styles.radioDot} /> : null}
            </View>
            <Text style={styles.optionText}>{option.label}</Text>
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
          placeholderTextColor="#A29E98"
          maxLength={maxLength}
          editable={!disabled && !full}
          returnKeyType="done"
          blurOnSubmit={false}
          accessibilityLabel={label}
          style={[styles.input, styles.tagInput, focused && styles.inputFocused, error && styles.inputError]}
        />
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`Add to ${label}`}
          disabled={disabled || full || !draft.trim()}
          onPress={add}
          style={({ pressed }) => [styles.addButton, (!draft.trim() || full) && styles.addButtonDisabled, pressed && styles.pressed]}
        >
          <Text style={styles.addButtonText}>Add</Text>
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
      {error ? <FieldError message={error} /> : hint ? <Text style={styles.hint}>{hint}</Text> : null}
    </View>
  );
}

export function InfoRow({ label, value }) {
  return (
    <View style={styles.infoRow}>
      <Text style={styles.infoLabel}>{label}</Text>
      <Text style={[styles.infoValue, !value && styles.infoEmpty]}>{value || 'Not set'}</Text>
    </View>
  );
}

export function ChipList({ label, items, tint }) {
  return (
    <View style={styles.block}>
      <Text style={styles.infoLabel}>{label}</Text>
      {items.length > 0 ? (
        <View style={[styles.chips, { marginTop: 8 }]}>
          {items.map((item) => (
            <Chip key={item} label={item} tint={tint} />
          ))}
        </View>
      ) : (
        <Text style={[styles.infoValue, styles.infoEmpty, { marginTop: 4, textAlign: 'left' }]}>None</Text>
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
