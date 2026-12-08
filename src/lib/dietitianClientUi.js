/**
 * FR-061 pure shaping helpers for dietitian client management UI.
 */

function asArray(value) {
  return Array.isArray(value) ? value : [];
}

function textOrNull(value) {
  if (value == null) return null;
  const text = String(value).trim();
  return text.length ? text : null;
}

function clientDisplayName(raw) {
  const name = textOrNull(raw?.displayName ?? raw?.DisplayName);
  if (name) return name;
  const goal = textOrNull(raw?.goal ?? raw?.Goal);
  if (goal) return `Client · ${goal}`;
  return 'Assigned client';
}

function formatWhen(value) {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return String(value);
  return date.toLocaleString(undefined, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });
}

function formatDay(value) {
  if (!value) return null;
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}/.test(value)) {
    return value.slice(0, 10);
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return String(value);
  return date.toLocaleDateString(undefined, { dateStyle: 'medium' });
}

function pickClientSummary(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const clientId = raw.clientId ?? raw.ClientId;
  if (!clientId) return null;
  return {
    clientId: String(clientId),
    displayName: clientDisplayName(raw),
    assignmentStatus: textOrNull(raw.assignmentStatus ?? raw.AssignmentStatus) || 'Active',
    assignedAt: raw.assignedAt ?? raw.AssignedAt ?? null,
    assignedAtLabel: formatWhen(raw.assignedAt ?? raw.AssignedAt),
    goal: textOrNull(raw.goal ?? raw.Goal),
    activityLevel: textOrNull(raw.activityLevel ?? raw.ActivityLevel),
  };
}

function pickClientList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickClientSummary)
    .filter(Boolean);
  return { items };
}

function pickAssessment(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const assessmentId = raw.assessmentId ?? raw.AssessmentId;
  if (!assessmentId) return null;
  return {
    assessmentId: String(assessmentId),
    assessedAt: raw.assessedAt ?? raw.AssessedAt ?? null,
    assessedAtLabel: formatWhen(raw.assessedAt ?? raw.AssessedAt),
    calorieTarget: raw.calorieTarget ?? raw.CalorieTarget ?? null,
    proteinTargetG: raw.proteinTargetG ?? raw.ProteinTargetG ?? null,
    carbTargetG: raw.carbTargetG ?? raw.CarbTargetG ?? null,
    fatTargetG: raw.fatTargetG ?? raw.FatTargetG ?? null,
    waterTargetMl: raw.waterTargetMl ?? raw.WaterTargetMl ?? null,
    nutritionalDirection: textOrNull(raw.nutritionalDirection ?? raw.NutritionalDirection),
  };
}

function pickPlan(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const planId = raw.planId ?? raw.PlanId;
  if (!planId) return null;
  return {
    planId: String(planId),
    startDate: raw.startDate ?? raw.StartDate ?? null,
    endDate: raw.endDate ?? raw.EndDate ?? null,
    startDateLabel: formatDay(raw.startDate ?? raw.StartDate),
    endDateLabel: formatDay(raw.endDate ?? raw.EndDate),
    status: textOrNull(raw.status ?? raw.Status) || 'Unknown',
    adaptationLevel: textOrNull(raw.adaptationLevel ?? raw.AdaptationLevel),
  };
}

function pickAppointment(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const appointmentId = raw.appointmentId ?? raw.AppointmentId;
  if (!appointmentId) return null;
  return {
    appointmentId: String(appointmentId),
    startsAt: raw.startsAt ?? raw.StartsAt ?? null,
    endsAt: raw.endsAt ?? raw.EndsAt ?? null,
    startsAtLabel: formatWhen(raw.startsAt ?? raw.StartsAt),
    endsAtLabel: formatWhen(raw.endsAt ?? raw.EndsAt),
    mode: textOrNull(raw.mode ?? raw.Mode) || 'Unknown',
    status: textOrNull(raw.status ?? raw.Status) || 'Unknown',
  };
}

function pickProgress(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const progressId = raw.progressId ?? raw.ProgressId;
  if (!progressId) return null;
  const weight = raw.weightKg ?? raw.WeightKg;
  return {
    progressId: String(progressId),
    recordedOn: raw.recordedOn ?? raw.RecordedOn ?? null,
    recordedOnLabel: formatDay(raw.recordedOn ?? raw.RecordedOn),
    weightKg: weight == null ? null : Number(weight),
    notes: textOrNull(raw.notes ?? raw.Notes),
  };
}

function pickOverview(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const clientId = raw.clientId ?? raw.ClientId;
  if (!clientId) return null;
  return {
    clientId: String(clientId),
    displayName: clientDisplayName(raw),
    assignmentStatus: textOrNull(raw.assignmentStatus ?? raw.AssignmentStatus) || 'Active',
    assignedAt: raw.assignedAt ?? raw.AssignedAt ?? null,
    assignedAtLabel: formatWhen(raw.assignedAt ?? raw.AssignedAt),
    goal: textOrNull(raw.goal ?? raw.Goal),
    activityLevel: textOrNull(raw.activityLevel ?? raw.ActivityLevel),
    gender: textOrNull(raw.gender ?? raw.Gender),
    heightCm: raw.heightCm ?? raw.HeightCm ?? null,
    weightKg: raw.weightKg ?? raw.WeightKg ?? null,
    preferredMealsPerDay: raw.preferredMealsPerDay ?? raw.PreferredMealsPerDay ?? null,
    allergies: asArray(raw.allergies ?? raw.Allergies).map(String).filter(Boolean),
    dietaryPreferences: asArray(raw.dietaryPreferences ?? raw.DietaryPreferences)
      .map(String)
      .filter(Boolean),
    cuisines: asArray(raw.cuisines ?? raw.Cuisines).map(String).filter(Boolean),
  };
}

function pickClientDetail(body) {
  if (!body || typeof body !== 'object') return null;
  const overview = pickOverview(body.overview ?? body.Overview);
  if (!overview) return null;
  return {
    overview,
    assessments: asArray(body.assessments ?? body.Assessments).map(pickAssessment).filter(Boolean),
    plans: asArray(body.plans ?? body.Plans).map(pickPlan).filter(Boolean),
    appointments: asArray(body.appointments ?? body.Appointments).map(pickAppointment).filter(Boolean),
    progress: asArray(body.progress ?? body.Progress).map(pickProgress).filter(Boolean),
  };
}

function describeClientListState({ loading, error, forbidden, items, query }) {
  if (loading) {
    return { kind: 'loading', title: 'Loading clients…', items: [] };
  }
  if (forbidden) {
    return {
      kind: 'forbidden',
      title: forbidden.title || 'Client management is for dietitian accounts.',
      hint: forbidden.hint || null,
      items: [],
    };
  }
  if (error) {
    return {
      kind: 'error',
      title: error.title || 'Clients could not be loaded.',
      hint: error.hint || null,
      items: [],
    };
  }
  const list = Array.isArray(items) ? items : [];
  if (list.length === 0) {
    const searched = Boolean(query && String(query).trim());
    return {
      kind: 'empty',
      title: searched ? 'No assigned clients match this search.' : 'No assigned clients yet.',
      hint: searched
        ? 'Try a different name or goal.'
        : 'Assigned clients will appear here when an Active assignment exists for your account.',
      items: [],
    };
  }
  return { kind: 'ready', title: null, items: list };
}

function describeClientDetailState({ loading, error, forbidden, notFound, detail }) {
  if (loading) {
    return { kind: 'loading', title: 'Loading client…' };
  }
  if (forbidden) {
    return {
      kind: 'forbidden',
      title: forbidden.title || 'Client management is for dietitian accounts.',
    };
  }
  if (notFound) {
    return {
      kind: 'notFound',
      title: notFound.title || 'That client is not assigned to you.',
    };
  }
  if (error) {
    return {
      kind: 'error',
      title: error.title || 'Client details could not be loaded.',
      hint: error.hint || null,
    };
  }
  if (!detail?.overview) {
    return {
      kind: 'notFound',
      title: 'That client is not assigned to you.',
    };
  }
  return { kind: 'ready', detail };
}

function sectionEmptyLabel(section) {
  switch (section) {
    case 'assessments':
      return 'No nutrition assessments for this client yet.';
    case 'plans':
      return 'No meal plans for this client yet.';
    case 'appointments':
      return 'No appointments with you for this client yet.';
    case 'progress':
      return 'No progress records for this client yet.';
    case 'assignable':
      return 'No Booked or Completed appointments are waiting for an assignment.';
    default:
      return 'Nothing to show yet.';
  }
}

function pickAssignableSummary(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const clientId = raw.clientId ?? raw.ClientId;
  if (!clientId) return null;
  return {
    clientId: String(clientId),
    displayName: clientDisplayName(raw),
    latestCareAt: raw.latestCareAt ?? raw.LatestCareAt ?? null,
    latestCareAtLabel: formatWhen(raw.latestCareAt ?? raw.LatestCareAt),
    latestCareStatus: textOrNull(raw.latestCareStatus ?? raw.LatestCareStatus) || 'Booked',
  };
}

function pickAssignableList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickAssignableSummary)
    .filter(Boolean);
  return { items };
}

function pickAssignmentAction(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const clientId = raw.clientId ?? raw.ClientId;
  if (!clientId) return null;
  return {
    clientId: String(clientId),
    displayName: clientDisplayName(raw),
    assignmentStatus: textOrNull(raw.assignmentStatus ?? raw.AssignmentStatus) || null,
    assignedAt: raw.assignedAt ?? raw.AssignedAt ?? null,
    assignedAtLabel: formatWhen(raw.assignedAt ?? raw.AssignedAt),
  };
}

module.exports = {
  pickClientSummary,
  pickClientList,
  pickClientDetail,
  pickOverview,
  pickAssignableList,
  pickAssignmentAction,
  describeClientListState,
  describeClientDetailState,
  clientDisplayName,
  sectionEmptyLabel,
  formatWhen,
  formatDay,
};
