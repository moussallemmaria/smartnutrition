/**
 * FR-060 pure shaping helpers for dietitian browse/search UI.
 */

function asArray(value) {
  return Array.isArray(value) ? value : [];
}

function pickPrice(raw) {
  const price = raw?.consultationPrice ?? raw?.ConsultationPrice;
  const currency = raw?.consultationCurrency ?? raw?.ConsultationCurrency;
  if (price == null || currency == null || String(currency).trim().length !== 3) {
    return { consultationPrice: null, consultationCurrency: null, priceLabel: null };
  }
  const amount = Number(price);
  if (!Number.isFinite(amount)) {
    return { consultationPrice: null, consultationCurrency: null, priceLabel: null };
  }
  const code = String(currency).trim().toUpperCase();
  return {
    consultationPrice: amount,
    consultationCurrency: code,
    priceLabel: `${amount.toLocaleString()} ${code}`,
  };
}

function pickModes(raw) {
  const online = raw?.offersOnline === true || raw?.OffersOnline === true;
  const inPerson = raw?.offersInPerson === true || raw?.OffersInPerson === true;
  const modes = [];
  if (online) modes.push('Online');
  if (inPerson) modes.push('In person');
  return { offersOnline: online, offersInPerson: inPerson, modesLabel: modes.length ? modes.join(' · ') : null };
}

function displayName(raw) {
  const name = raw?.fullName ?? raw?.FullName;
  const specialty = raw?.specialization ?? raw?.Specialization;
  if (name && String(name).trim()) return String(name).trim();
  if (specialty && String(specialty).trim()) return String(specialty).trim();
  return 'Verified dietitian';
}

function pickDietitianSummary(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const dietitianId = raw.dietitianId ?? raw.DietitianId;
  if (!dietitianId) return null;
  const price = pickPrice(raw);
  const modes = pickModes(raw);
  const languages = asArray(raw.languages ?? raw.Languages).map(String);
  return {
    dietitianId: String(dietitianId),
    fullName: raw.fullName ?? raw.FullName ?? null,
    displayName: displayName(raw),
    specialization: raw.specialization ?? raw.Specialization ?? null,
    languages,
    languagesLabel: languages.length ? languages.join(', ') : null,
    ...price,
    ...modes,
    clinicId: raw.clinicId ?? raw.ClinicId ?? null,
    clinicName: raw.clinicName ?? raw.ClinicName ?? null,
    // FR-076: affiliated dietitians keep their clinic name; dietitians without a clinic are "Independent".
    affiliationLabel: (raw.clinicName ?? raw.ClinicName) ? `Clinic: ${raw.clinicName ?? raw.ClinicName}` : 'Independent',
    clinicAddress: raw.clinicAddress ?? raw.ClinicAddress ?? null,
    hasOpenAvailability: raw.hasOpenAvailability === true || raw.HasOpenAvailability === true,
    nextAvailableAt: raw.nextAvailableAt ?? raw.NextAvailableAt ?? null,
  };
}

function pickDietitianList(body) {
  const items = asArray(body?.items ?? body?.Items)
    .map(pickDietitianSummary)
    .filter(Boolean);
  const totalVerifiedRaw = body?.totalVerified ?? body?.TotalVerified;
  const totalVerified =
    totalVerifiedRaw == null || totalVerifiedRaw === ''
      ? items.length
      : Number(totalVerifiedRaw);
  return {
    items,
    totalVerified: Number.isFinite(totalVerified) ? totalVerified : items.length,
  };
}

function pickAvailabilityWindow(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const startsAt = raw.startsAt ?? raw.StartsAt;
  const endsAt = raw.endsAt ?? raw.EndsAt;
  const mode = raw.mode ?? raw.Mode;
  if (!startsAt || !endsAt || !mode) return null;
  return {
    startsAt: String(startsAt),
    endsAt: String(endsAt),
    mode: String(mode),
  };
}

function pickDietitianProfile(raw) {
  const summary = pickDietitianSummary(raw);
  if (!summary) return null;
  const upcoming = asArray(raw.upcomingAvailability ?? raw.UpcomingAvailability)
    .map(pickAvailabilityWindow)
    .filter(Boolean);
  return {
    ...summary,
    verificationStatus: raw.verificationStatus ?? raw.VerificationStatus ?? 'Verified',
    upcomingAvailability: upcoming,
  };
}

function describeDietitianBrowseState({ loading, error, items, query, totalVerified }) {
  if (loading) {
    return { kind: 'loading', title: 'Loading dietitians…', items: [] };
  }
  if (error) {
    return {
      kind: 'error',
      title: error.title || 'Dietitians could not be loaded.',
      hint: error.hint || null,
      items: [],
    };
  }
  const list = Array.isArray(items) ? items : [];
  if (list.length === 0) {
    const filtered = Boolean(
      query && Object.values(query).some((value) => value != null && String(value) !== ''),
    );
    const catalogEmpty =
      !filtered && (totalVerified == null || Number(totalVerified) === 0 || Number.isNaN(Number(totalVerified)));
    return {
      kind: 'empty',
      title: filtered
        ? 'No dietitians match these filters.'
        : 'No verified dietitians are available yet.',
      hint: filtered
        ? 'Try clearing a filter or changing your search.'
        : catalogEmpty
          ? 'This environment has no Verified dietitian profiles in the directory yet. Unverified accounts stay hidden.'
          : null,
      items: [],
      catalogEmpty,
    };
  }
  return { kind: 'ready', title: null, items: list, catalogEmpty: false };
}

function selectionLabel(selection) {
  if (!selection) return null;
  return selection.fullName || selection.specialization || 'Selected dietitian';
}

module.exports = {
  pickDietitianSummary,
  pickDietitianList,
  pickDietitianProfile,
  describeDietitianBrowseState,
  displayName,
  selectionLabel,
  pickPrice,
};
