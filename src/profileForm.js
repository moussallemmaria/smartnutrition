// Mirrors Profiles/ProfileRules.cs so most mistakes are caught before a request.
// The server repeats every check and remains the authority.

export const LIMITS = {
  minimumAge: 18,
  minHeightCm: 100,
  maxHeightCm: 250,
  minWeightKg: 30,
  maxWeightKg: 350,
  maxDailyBudget: 99999999.99,
  fullName: 120,
  planningPreferences: 500,
  foodDislike: 160,
  foodDislikes: 50,
  condition: 120,
  conditions: 20,
};

const pad = (value) => String(value).padStart(2, '0');

function parseNumber(text) {
  const trimmed = String(text ?? '').trim().replace(',', '.');
  if (trimmed === '') return null;
  const value = Number(trimmed);
  return Number.isFinite(value) ? value : NaN;
}

// Returns an ISO date (yyyy-mm-dd) or null when the parts do not form a real date.
export function composeDate(day, month, year) {
  const d = Number(day);
  const m = Number(month);
  const y = Number(year);
  if (!Number.isInteger(d) || !Number.isInteger(m) || !Number.isInteger(y) || String(year).length !== 4) return null;
  const date = new Date(Date.UTC(y, m - 1, d));
  if (date.getUTCFullYear() !== y || date.getUTCMonth() !== m - 1 || date.getUTCDate() !== d) return null;
  return `${y}-${pad(m)}-${pad(d)}`;
}

export function ageOn(isoDate, today = new Date()) {
  const [y, m, d] = isoDate.split('-').map(Number);
  let age = today.getFullYear() - y;
  if (today.getMonth() + 1 < m || (today.getMonth() + 1 === m && today.getDate() < d)) age -= 1;
  return age;
}

export function emptyForm(fullName = '') {
  return {
    fullName,
    dobDay: '',
    dobMonth: '',
    dobYear: '',
    gender: null,
    heightCm: '',
    weightKg: '',
    activityLevel: null,
    workoutType: null,
    goal: null,
    allergenIds: [],
    dietaryPreferenceIds: [],
    cuisineIds: [],
    foodDislikes: [],
    medicalConditions: [],
    preferredMealsPerDay: null,
    dailyBudget: '',
    budgetCurrency: null,
    planningPreferences: '',
  };
}

export function formFromProfile(profile) {
  const [year = '', month = '', day = ''] = (profile.dateOfBirth ?? '').split('-');
  return {
    fullName: profile.fullName ?? '',
    dobDay: day ? String(Number(day)) : '',
    dobMonth: month ? String(Number(month)) : '',
    dobYear: year,
    gender: profile.gender ?? null,
    heightCm: profile.heightCm != null ? String(profile.heightCm) : '',
    weightKg: profile.weightKg != null ? String(profile.weightKg) : '',
    activityLevel: profile.activityLevel ?? null,
    workoutType: profile.workoutType ?? null,
    goal: profile.goal ?? null,
    allergenIds: profile.allergenIds ?? [],
    dietaryPreferenceIds: profile.dietaryPreferenceIds ?? [],
    cuisineIds: profile.cuisineIds ?? [],
    foodDislikes: profile.foodDislikes ?? [],
    medicalConditions: (profile.medicalConditions ?? []).map((condition) => condition.name),
    preferredMealsPerDay: profile.preferredMealsPerDay ?? null,
    dailyBudget: profile.dailyBudget != null ? String(profile.dailyBudget) : '',
    budgetCurrency: profile.budgetCurrency ?? null,
    planningPreferences: profile.planningPreferences ?? '',
  };
}

export function requestFromForm(form) {
  const budget = parseNumber(form.dailyBudget);
  const planning = form.planningPreferences.trim();
  return {
    fullName: form.fullName.trim(),
    dateOfBirth: composeDate(form.dobDay, form.dobMonth, form.dobYear),
    gender: form.gender,
    heightCm: parseNumber(form.heightCm),
    weightKg: parseNumber(form.weightKg),
    activityLevel: form.activityLevel,
    workoutType: form.workoutType,
    goal: form.goal,
    dailyBudget: budget,
    budgetCurrency: budget == null ? null : form.budgetCurrency,
    preferredMealsPerDay: form.preferredMealsPerDay,
    planningPreferences: planning === '' ? null : planning,
    allergenIds: form.allergenIds,
    dietaryPreferenceIds: form.dietaryPreferenceIds,
    cuisineIds: form.cuisineIds,
    foodDislikes: form.foodDislikes,
    medicalConditions: form.medicalConditions,
  };
}

export function validateProfile(form, today = new Date()) {
  const errors = {};
  const request = requestFromForm(form);

  if (request.fullName.length < 2) errors.fullName = 'Enter your full name.';
  else if (request.fullName.length > LIMITS.fullName) errors.fullName = `Full name must be ${LIMITS.fullName} characters or fewer.`;

  const hasDateInput = form.dobDay || form.dobMonth || form.dobYear;
  if (!hasDateInput) errors.dateOfBirth = 'Enter your date of birth.';
  else if (!request.dateOfBirth) errors.dateOfBirth = 'Enter a valid date of birth.';
  else {
    const age = ageOn(request.dateOfBirth, today);
    if (age < 0 || age > 120) errors.dateOfBirth = 'Enter a valid date of birth.';
    else if (age < LIMITS.minimumAge) errors.dateOfBirth = `SmartNutrition is for adults aged ${LIMITS.minimumAge} and over.`;
  }

  if (!request.gender) errors.gender = 'Choose your gender.';

  const height = request.heightCm;
  if (height == null || Number.isNaN(height) || height < LIMITS.minHeightCm || height > LIMITS.maxHeightCm) {
    errors.heightCm = `Enter a height between ${LIMITS.minHeightCm} and ${LIMITS.maxHeightCm} cm.`;
  }

  const weight = request.weightKg;
  if (weight == null || Number.isNaN(weight) || weight < LIMITS.minWeightKg || weight > LIMITS.maxWeightKg) {
    errors.weightKg = `Enter a weight between ${LIMITS.minWeightKg} and ${LIMITS.maxWeightKg} kg.`;
  }

  if (!request.activityLevel) errors.activityLevel = 'Choose your activity level.';
  if (!request.goal) errors.goal = 'Choose your goal.';

  const budget = request.dailyBudget;
  if (budget != null) {
    if (Number.isNaN(budget) || budget <= 0 || budget > LIMITS.maxDailyBudget) errors.dailyBudget = 'Enter a daily budget greater than zero.';
    if (!form.budgetCurrency) errors.budgetCurrency = 'Choose the budget currency.';
  }

  if (request.planningPreferences && request.planningPreferences.length > LIMITS.planningPreferences) {
    errors.planningPreferences = `Planning notes must be ${LIMITS.planningPreferences} characters or fewer.`;
  }

  return errors;
}
