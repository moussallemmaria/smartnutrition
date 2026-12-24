import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Keyboard, Pressable, StyleSheet, Text, View } from 'react-native';
import { getProfile, getProfileOptions, saveProfile } from '../../api/profile';
import { ChoiceChips, FieldError, FieldLabel, OptionList, TagInput } from '../../components/form';
import { NumericKeyboardAccessory } from '../../components/NumericKeyboardAccessory';
import { ScreenShell } from '../../components/ScreenShell';
import { StepShell } from '../../components/StepShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { invalidateUserData } from '../../lib/apiCache';
import { BUDGET_KEYBOARD_ACCESSORY_ID, selectBudgetCurrency } from '../../lib/keyboardUi';
import { DEFAULT_ROUTE, opensReturnRouteDirectly, resolveProfileStep, resolveReturnRoute } from '../../lib/profileReturn';
import { PART_TITLES, PROFILE_SECTIONS, resolveProfileSection } from '../../lib/profileSections';
import { emptyForm, formFromProfile, LIMITS, requestFromForm, validateProfile } from '../../profileForm';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

const STEPS = [
  {
    key: 'you',
    icon: '👋',
    tint: colors.yellow,
    title: "Let's start with you",
    description: 'SmartNutrition is for adults aged 18 and over.',
    fields: ['fullName', 'dateOfBirth'],
  },
  {
    key: 'body',
    icon: '📏',
    tint: colors.blue,
    title: 'About your body',
    description: 'Used to estimate your daily energy needs.',
    fields: ['gender', 'heightCm', 'weightKg'],
  },
  {
    key: 'activity',
    icon: '🏃',
    tint: colors.green,
    title: 'How active are you?',
    description: 'Think about a typical week.',
    fields: ['activityLevel'],
  },
  {
    key: 'goal',
    icon: '🎯',
    tint: colors.peach,
    title: "What's your goal?",
    description: 'You can change it any time.',
    fields: ['goal', 'workoutType'],
  },
  {
    key: 'allergies',
    icon: '⚠️',
    tint: colors.pink,
    title: 'Any food allergies?',
    description: 'Meal plans will leave these out. Skip if none.',
    fields: ['allergenIds'],
  },
  {
    key: 'diet',
    icon: '🥦',
    tint: colors.green,
    title: 'Dietary preferences',
    description: 'Choose any that apply.',
    fields: ['dietaryPreferenceIds'],
  },
  {
    key: 'cuisines',
    icon: '🍲',
    tint: colors.yellow,
    title: 'Cuisines you love',
    description: "We'll lean towards these in your meal plans.",
    fields: ['cuisineIds'],
  },
  {
    key: 'dislikes',
    icon: '🙅',
    tint: colors.peach,
    title: "Foods you'd rather skip",
    description: 'Type a food and tap Add.',
    fields: ['foodDislikes'],
  },
  {
    key: 'planning',
    icon: '🗓️',
    tint: colors.lavender,
    title: 'Meals and budget',
    description: 'Both are optional.',
    fields: ['preferredMealsPerDay', 'dailyBudget', 'budgetCurrency'],
  },
  {
    key: 'notes',
    icon: '📝',
    tint: colors.blue,
    title: 'Anything else for your plan?',
    description: 'For example: quick breakfasts, or I cook on weekends.',
    fields: ['planningPreferences'],
  },
  {
    key: 'health',
    icon: '🩺',
    tint: colors.pink,
    title: 'Medical conditions',
    description: 'If you add one, a dietitian reviews it before automatic meal plans are created.',
    fields: ['medicalConditions'],
  },
];

const toChoices = (lookup) => (lookup ?? []).map((item) => ({ value: item.id, label: item.name }));
const pick = (errors, fields) =>
  Object.fromEntries(Object.entries(errors).filter(([field]) => fields.includes(field)));

export default function EditProfile() {
  const { returnTo, step: stepParam, section: sectionParam } = useLocalSearchParams();
  const returnRoute = resolveReturnRoute(returnTo);
  const [status, setStatus] = useState('loading');
  const [options, setOptions] = useState(null);
  const [form, setForm] = useState(emptyForm());
  const [isNew, setIsNew] = useState(true);
  const [step, setStep] = useState(0);
  // 2026-12-08: edit one section of an existing profile on a single page.
  const [section, setSection] = useState(null);
  const [direction, setDirection] = useState(1);
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [saving, setSaving] = useState(false);
  const tokenRef = useRef(null);
  const monthRef = useRef(null);
  const yearRef = useRef(null);
  const weightRef = useRef(null);

  const expire = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    setStatus('loading');
    setMessage(null);
    const session = await loadSession();
    if (!session) {
      await expire();
      return;
    }
    tokenRef.current = session.accessToken;

    const [optionsResult, profileResult] = await Promise.all([
      getProfileOptions(session.accessToken),
      getProfile(session.accessToken),
    ]);
    if (optionsResult.unauthorized || profileResult.unauthorized) {
      await expire();
      return;
    }
    if (!optionsResult.ok) {
      setMessage(optionsResult);
      setStatus('error');
      return;
    }
    if (!profileResult.ok && !profileResult.notFound) {
      setMessage(profileResult);
      setStatus('error');
      return;
    }

    setOptions(optionsResult.options);
    if (profileResult.ok) {
      setForm(formFromProfile(profileResult.profile));
      setIsNew(false);
      setSection(resolveProfileSection(sectionParam, { hasExistingProfile: true }));
      const deepLinkStep = resolveProfileStep(stepParam, { hasExistingProfile: true });
      setStep(deepLinkStep ?? 0);
    } else {
      setForm(emptyForm(session.user?.fullName ?? ''));
      setIsNew(true);
      // New onboarding always starts at step 1 (index 0), even if a deep link is present.
      setStep(0);
    }
    setStatus('ready');
  }, [expire, stepParam, sectionParam]);

  useEffect(() => {
    load();
  }, [load]);

  const set = (key) => (value) => setForm((current) => ({ ...current, [key]: value }));
  const close = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  const goTo = (target) => {
    setDirection(target > step ? 1 : -1);
    setStep(target);
    setMessage(null);
  };

  const save = async () => {
    if (saving) return;
    const errors = validateProfile(form);
    setFieldErrors(errors);
    const firstInvalid = STEPS.findIndex((item) => item.fields.some((field) => errors[field]));
    if (firstInvalid >= 0) {
      if (section) {
        const inSection = PROFILE_SECTIONS[section].steps.includes(STEPS[firstInvalid].key);
        setMessage({
          kind: 'warning',
          title: inSection
            ? 'Check the highlighted fields, then save again.'
            : `Please complete "${STEPS[firstInvalid].title}" in your profile first.`,
        });
        return;
      }
      goTo(firstInvalid);
      return;
    }

    setSaving(true);
    setMessage(null);
    try {
      const result = await saveProfile(tokenRef.current, requestFromForm(form));
      if (result.unauthorized) {
        await expire();
        return;
      }
      if (result.ok) {
        invalidateUserData();
        // FR-009 / FR-028: return to the screen that opened the editor when known.
        if (returnRoute !== DEFAULT_ROUTE && !opensReturnRouteDirectly(returnRoute) && router.canGoBack()) router.back();
        else router.replace(returnRoute);
        return;
      }
      const serverErrors = result.fieldErrors ?? {};
      setFieldErrors(serverErrors);
      const serverStep = STEPS.findIndex((item) => item.fields.some((field) => serverErrors[field]));
      if (!section && serverStep >= 0 && serverStep !== step) goTo(serverStep);
      setMessage({ kind: result.kind, title: result.title, errors: result.errors });
    } finally {
      setSaving(false);
    }
  };

  const next = () => {
    const current = STEPS[step];
    const errors = pick(validateProfile(form), current.fields);
    setFieldErrors((all) => ({
      ...Object.fromEntries(Object.entries(all).filter(([field]) => !current.fields.includes(field))),
      ...errors,
    }));
    if (Object.keys(errors).length > 0) return;
    if (step === STEPS.length - 1) save();
    else goTo(step + 1);
  };

  if (status === 'loading') {
    return (
      <ScreenShell variant="modern" onBack={close}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (status === 'error') {
    return (
      <ScreenShell variant="modern" title="Your profile" onBack={close}>
        <MessageBox {...message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  const busy = saving;

  if (section) {
    const info = PROFILE_SECTIONS[section];
    const sectionSteps = STEPS.filter((item) => info.steps.includes(item.key));
    return (
      <StepShell
        step={0}
        total={1}
        direction={1}
        icon={info.icon}
        tint={sectionSteps[0]?.tint}
        title={info.title}
        description={info.description}
        onClose={close}
        showProgress={false}
        footer={
          <>
            {message ? <View style={styles.message}><MessageBox {...message} /></View> : null}
            <PrimaryButton title="Save changes" onPress={save} loading={saving} showArrow={false} />
          </>
        }
      >
        {sectionSteps.map((item) => (
          <View key={item.key} style={styles.sectionPart}>
            {sectionSteps.length > 1 ? <Text style={styles.sectionPartTitle}>{PART_TITLES[item.key] ?? item.title}</Text> : null}
            {renderStep(item.key)}
          </View>
        ))}
      </StepShell>
    );
  }

  const current = STEPS[step];
  const last = step === STEPS.length - 1;

  const footer = (
    <>
      {message ? <View style={styles.message}><MessageBox {...message} /></View> : null}
      <View style={styles.buttons}>
        {step > 0 ? (
          <Pressable
            onPress={() => goTo(step - 1)}
            disabled={busy}
            accessibilityRole="button"
            accessibilityLabel="Back"
            style={({ pressed }) => [styles.backButton, pressed && { opacity: 0.8 }]}
          >
            <Text style={styles.backText}>←</Text>
          </Pressable>
        ) : null}
        <View style={styles.nextWrap}>
          <PrimaryButton
            title={last ? (isNew ? 'Save profile' : 'Save changes') : 'Next'}
            onPress={next}
            loading={saving}
            showArrow={!last}
          />
        </View>
      </View>
    </>
  );

  // Editing an existing profile should not force a walk through every step.
  const saveNow = !isNew && !last ? (
    <Pressable onPress={save} disabled={busy} accessibilityRole="button" hitSlop={8} style={styles.saveNow}>
      <Text style={styles.saveNowText}>Save</Text>
    </Pressable>
  ) : null;

  return (
    <StepShell
      step={step}
      total={STEPS.length}
      direction={direction}
      icon={current.icon}
      tint={current.tint}
      title={current.title}
      description={current.description}
      onClose={close}
      topAction={saveNow}
      footer={footer}
    >
      {renderStep(current.key)}
    </StepShell>
  );

  function renderStep(key) {
    switch (key) {
      case 'you':
        return (
          <>
            <Field
              label="Full name"
              value={form.fullName}
              onChangeText={set('fullName')}
              error={fieldErrors.fullName}
              placeholder="Your name"
              autoCapitalize="words"
              autoComplete="name"
              textContentType="name"
              maxLength={LIMITS.fullName}
              editable={!busy}
            />
            <FieldLabel>Date of birth</FieldLabel>
            <View style={styles.row}>
              <View style={styles.flex1}>
                <Field
                  label="Day"
                  value={form.dobDay}
                  onChangeText={(text) => {
                    set('dobDay')(text.replace(/\D/g, ''));
                    if (text.length === 2) monthRef.current?.focus();
                  }}
                  placeholder="DD"
                  keyboardType="number-pad"
                  maxLength={2}
                  editable={!busy}
                />
              </View>
              <View style={styles.flex1}>
                <Field
                  ref={monthRef}
                  label="Month"
                  value={form.dobMonth}
                  onChangeText={(text) => {
                    set('dobMonth')(text.replace(/\D/g, ''));
                    if (text.length === 2) yearRef.current?.focus();
                  }}
                  placeholder="MM"
                  keyboardType="number-pad"
                  maxLength={2}
                  editable={!busy}
                />
              </View>
              <View style={styles.year}>
                <Field
                  ref={yearRef}
                  label="Year"
                  value={form.dobYear}
                  onChangeText={(text) => set('dobYear')(text.replace(/\D/g, ''))}
                  placeholder="YYYY"
                  keyboardType="number-pad"
                  maxLength={4}
                  editable={!busy}
                />
              </View>
            </View>
            <View style={styles.afterRow}>
              <FieldError message={fieldErrors.dateOfBirth} />
            </View>
          </>
        );

      case 'body':
        return (
          <>
            <View style={styles.block}>
              <FieldLabel>Gender</FieldLabel>
              <ChoiceChips options={options.genders} value={form.gender} onChange={set('gender')} tint={colors.blue} disabled={busy} />
              <FieldError message={fieldErrors.gender} />
            </View>
            <View style={styles.row}>
              <View style={styles.flex1}>
                <Field
                  label="Height (cm)"
                  value={form.heightCm}
                  onChangeText={set('heightCm')}
                  error={fieldErrors.heightCm}
                  placeholder="170"
                  keyboardType="decimal-pad"
                  maxLength={6}
                  returnKeyType="next"
                  onSubmitEditing={() => weightRef.current?.focus()}
                  editable={!busy}
                />
              </View>
              <View style={styles.flex1}>
                <Field
                  ref={weightRef}
                  label="Weight (kg)"
                  value={form.weightKg}
                  onChangeText={set('weightKg')}
                  error={fieldErrors.weightKg}
                  placeholder="65"
                  keyboardType="decimal-pad"
                  maxLength={6}
                  editable={!busy}
                />
              </View>
            </View>
          </>
        );

      case 'activity':
        return (
          <>
            <OptionList options={options.activityLevels} value={form.activityLevel} onChange={set('activityLevel')} disabled={busy} />
            <FieldError message={fieldErrors.activityLevel} />
          </>
        );

      case 'goal':
        return (
          <>
            <View style={styles.block}>
              <OptionList options={options.goals} value={form.goal} onChange={set('goal')} disabled={busy} />
              <FieldError message={fieldErrors.goal} />
            </View>
            <FieldLabel optional>Workout type</FieldLabel>
            <ChoiceChips
              options={options.workoutTypes}
              value={form.workoutType}
              onChange={set('workoutType')}
              allowClear
              tint={colors.peach}
              disabled={busy}
            />
            <FieldError message={fieldErrors.workoutType} />
          </>
        );

      case 'allergies':
        return (
          <LookupStep
            choices={toChoices(options.allergens)}
            value={form.allergenIds}
            onChange={set('allergenIds')}
            tint={colors.pink}
            error={fieldErrors.allergenIds}
            disabled={busy}
          />
        );

      case 'diet':
        return (
          <LookupStep
            choices={toChoices(options.dietaryPreferences)}
            value={form.dietaryPreferenceIds}
            onChange={set('dietaryPreferenceIds')}
            tint={colors.green}
            error={fieldErrors.dietaryPreferenceIds}
            disabled={busy}
          />
        );

      case 'cuisines':
        return (
          <LookupStep
            choices={toChoices(options.cuisines)}
            value={form.cuisineIds}
            onChange={set('cuisineIds')}
            tint={colors.yellow}
            error={fieldErrors.cuisineIds}
            disabled={busy}
          />
        );

      case 'dislikes':
        return (
          <TagInput
            label="Foods you dislike"
            values={form.foodDislikes}
            onChange={set('foodDislikes')}
            placeholder="e.g. olives"
            maxLength={LIMITS.foodDislike}
            maxCount={LIMITS.foodDislikes}
            tint={colors.peach}
            disabled={busy}
            error={fieldErrors.foodDislikes}
          />
        );

      case 'planning':
        return (
          <>
            <View style={styles.block}>
              <FieldLabel optional>Meals per day</FieldLabel>
              <ChoiceChips
                options={Array.from({ length: options.maxMealsPerDay - options.minMealsPerDay + 1 }, (_, index) => {
                  const meals = options.minMealsPerDay + index;
                  return { value: meals, label: String(meals) };
                })}
                value={form.preferredMealsPerDay}
                onChange={set('preferredMealsPerDay')}
                allowClear
                tint={colors.lavender}
                disabled={busy}
              />
              <FieldError message={fieldErrors.preferredMealsPerDay} />
            </View>
            <Field
              label="Daily food budget (optional)"
              value={form.dailyBudget}
              onChangeText={set('dailyBudget')}
              error={fieldErrors.dailyBudget}
              placeholder="Amount"
              keyboardType="decimal-pad"
              inputAccessoryViewID={BUDGET_KEYBOARD_ACCESSORY_ID}
              maxLength={12}
              editable={!busy}
            />
            <NumericKeyboardAccessory nativeID={BUDGET_KEYBOARD_ACCESSORY_ID} />
            {form.dailyBudget.trim() ? (
              <>
                <FieldLabel>Currency</FieldLabel>
                <ChoiceChips
                  options={options.currencies}
                  value={form.budgetCurrency}
                  onChange={(currency) => {
                    setForm((current) => selectBudgetCurrency(current, currency, Keyboard));
                  }}
                  tint={colors.lavender}
                  disabled={busy}
                />
                <FieldError message={fieldErrors.budgetCurrency} />
              </>
            ) : null}
          </>
        );

      case 'notes':
        return (
          <Field
            label="Notes (optional)"
            value={form.planningPreferences}
            onChangeText={set('planningPreferences')}
            error={fieldErrors.planningPreferences}
            hint={`${form.planningPreferences.length}/${LIMITS.planningPreferences}`}
            placeholder="Tell us how you like to eat"
            multiline
            maxLength={LIMITS.planningPreferences}
            style={styles.multiline}
            editable={!busy}
          />
        );

      case 'health':
        return (
          <TagInput
            label="Medical conditions"
            values={form.medicalConditions}
            onChange={set('medicalConditions')}
            placeholder="e.g. type 2 diabetes"
            maxLength={LIMITS.condition}
            maxCount={LIMITS.conditions}
            tint={colors.pink}
            disabled={busy}
            error={fieldErrors.medicalConditions}
            hint="Leave empty if none."
          />
        );

      default:
        return null;
    }
  }
}

function LookupStep({ choices, value, onChange, tint, error, disabled }) {
  if (choices.length === 0) {
    return <Text style={styles.empty}>No options are available yet. You can skip this step.</Text>;
  }
  return (
    <>
      <ChoiceChips options={choices} value={value} onChange={onChange} multiple tint={tint} disabled={disabled} />
      <FieldError message={error} />
    </>
  );
}

const styles = calmSheet({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
  },
  row: {
    flexDirection: 'row',
    gap: 10,
  },
  sectionPart: {
    gap: 8,
    marginBottom: 14,
  },
  sectionPartTitle: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  flex1: {
    flex: 1,
  },
  year: {
    flex: 1.5,
  },
  afterRow: {
    marginTop: -10,
  },
  block: {
    marginBottom: 16,
  },
  multiline: {
    minHeight: 140,
    paddingTop: 14,
    textAlignVertical: 'top',
  },
  empty: {
    fontSize: 14,
    color: colors.muted,
  },
  message: {
    marginTop: -16,
    marginBottom: 10,
  },
  buttons: {
    flexDirection: 'row',
    gap: 10,
  },
  backButton: {
    width: 54,
    height: 54,
    borderRadius: radius.pill,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    alignItems: 'center',
    justifyContent: 'center',
  },
  backText: {
    fontSize: 20,
    color: colors.text,
  },
  nextWrap: {
    flex: 1,
  },
  saveNow: {
    minHeight: 42,
    paddingHorizontal: 14,
    borderRadius: 14,
    backgroundColor: colors.green,
    alignItems: 'center',
    justifyContent: 'center',
  },
  saveNowText: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.buttonText,
  },
});
