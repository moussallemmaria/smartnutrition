import * as ImagePicker from 'expo-image-picker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import Svg, { Circle, Defs, Line, LinearGradient, Path, Rect, Stop } from 'react-native-svg';
import { ActivityIndicator, Image, Modal, Platform, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  analyzeBodyAssessment,
  createBodyAssessment,
  getBodyAssessmentProvider,
  getLatestBodyAssessment,
  removeBodyPhoto,
  retryBodyPhotoCleanup,
  setBodyPhotoRetention,
  uploadBodyPhoto,
} from '../../api/bodyAssessment';
import { ScreenShell } from '../../components/ScreenShell';
import { PillButton, TONES } from '../../components/modern';
import { ProcessingState } from '../../components/ProcessingState';
import { BottomSheet, CalmRow, SoftNote } from '../../components/calmPage';
import { showDevTools } from '../../lib/devFlags';
import {
  bumpAssessmentEpoch,
  shouldAcceptAssessmentRefresh,
} from '../../lib/assessmentStateGate';
import {
  pickRetentionFields,
  shouldPromptPhotoRetention,
} from '../../lib/bodyPhotoRetentionUi';
import {
  CONSENT_VERSION,
  analyzeButtonTitle,
  analyzingText,
  consentCopy,
  describeAnalysis,
  normalizeProvider,
} from '../../lib/bodyAssessmentAiUi';
import {
  mimeFromName,
  normalizeNativePickMime,
} from '../../lib/nativePickMime';
import { afterRemovalFailure, needsRefresh } from '../../lib/bodyPhotoRemoval';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';


const DEV_TOOLS = showDevTools();

const VIEWS = ['Front', 'Side', 'Back'];
const MAX_BYTES = 5 * 1024 * 1024;
const ALLOWED_TYPES = new Set(['image/jpeg', 'image/png', 'image/webp']);

function uploadDiag(message, detail) {
  // Temporary FR-006 diagnostics. Never log tokens or image bytes.
  if (detail === undefined) {
    console.log(`[fr006-upload] ${message}`);
    return;
  }
  console.log(`[fr006-upload] ${message}`, detail);
}

function extensionForMime(mime) {
  if (mime === 'image/png') return 'png';
  if (mime === 'image/webp') return 'webp';
  return 'jpg';
}

function assessmentIdOf(value) {
  return value?.bodyAssessmentId ?? value?.BodyAssessmentId ?? null;
}

function previewUrlFor(assessment, view) {
  const photos = assessment?.photos ?? assessment?.Photos ?? [];
  const match = photos.find((photo) => (photo.view ?? photo.View) === view);
  return match?.previewUrl ?? match?.PreviewUrl ?? null;
}

async function pickWebImage() {
  if (typeof document === 'undefined') return { ok: false, cancelled: true };
  return new Promise((resolve) => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'image/jpeg,image/png,image/webp';
    input.onchange = () => {
      const file = input.files?.[0] ?? null;
      if (!file) {
        resolve({ ok: false, cancelled: true });
        return;
      }
      if (!ALLOWED_TYPES.has(file.type) || file.size > MAX_BYTES) {
        resolve({
          ok: false,
          cancelled: false,
          title: 'Use a JPEG, PNG, or WebP image that is 5 MB or smaller.',
        });
        return;
      }
      resolve({ ok: true, file });
    };
    input.click();
  });
}

async function pickNativeImage() {
  const permission = await ImagePicker.requestMediaLibraryPermissionsAsync();
  if (!permission.granted) {
    uploadDiag('picker permission denied');
    return {
      ok: false,
      cancelled: false,
      title: 'Photo library permission is required to choose a sample body-assessment image.',
    };
  }

  uploadDiag('picker opened');
  let result;
  try {
    result = await ImagePicker.launchImageLibraryAsync({
      mediaTypes: ['images'],
      allowsEditing: false,
      // Slightly compress on device so LAN uploads via the 5228 proxy finish
      // before the client timeout (full-resolution iPhone photos are often huge).
      quality: 0.8,
      // iOS 14+: prefer a compatible representation so HEIC library photos become
      // JPEG and pass server magic-byte checks instead of dying in client validation.
      preferredAssetRepresentationMode:
        ImagePicker.UIImagePickerPreferredAssetRepresentationMode?.Compatible ??
        'compatible',
    });
  } catch (error) {
    uploadDiag('picker open failed', { name: error?.name ?? 'Error' });
    return {
      ok: false,
      cancelled: false,
      title: 'The image picker could not be opened. Try again or use the web app.',
    };
  }

  if (result.canceled || !result.assets?.length) {
    uploadDiag('picker cancelled or empty');
    return { ok: false, cancelled: true };
  }

  const asset = result.assets[0];
  uploadDiag('image selected', {
    platform: Platform.OS,
    hasUri: Boolean(asset.uri),
    uriScheme: typeof asset.uri === 'string' ? asset.uri.split(':')[0] : null,
    mimeType: asset.mimeType ?? null,
    hasFileName: Boolean(asset.fileName),
    fileSize: typeof asset.fileSize === 'number' ? asset.fileSize : null,
  });

  const normalized = normalizeNativePickMime(asset.mimeType, asset.fileName, asset.uri);
  if (!normalized.ok || !ALLOWED_TYPES.has(normalized.mime)) {
    uploadDiag('asset validation failed', {
      reason: normalized.reason,
      mime: normalized.mime,
    });
    return {
      ok: false,
      cancelled: false,
      title: 'Use a JPEG, PNG, or WebP image.',
    };
  }

  if (typeof asset.fileSize === 'number' && asset.fileSize > MAX_BYTES) {
    uploadDiag('asset validation failed', { reason: 'too-large', fileSize: asset.fileSize });
    return {
      ok: false,
      cancelled: false,
      title: 'The image must be 5 MB or smaller.',
    };
  }

  if (!asset.uri) {
    uploadDiag('asset validation failed', { reason: 'missing-uri' });
    return {
      ok: false,
      cancelled: false,
      title: 'The selected image could not be read. Try another photo.',
    };
  }

  uploadDiag('asset validation passed', {
    mime: normalized.mime,
    reason: normalized.reason,
  });

  const name =
    asset.fileName && !/\.heic$/i.test(asset.fileName) && !/\.heif$/i.test(asset.fileName)
      ? asset.fileName
      : `sample-${Date.now()}.${extensionForMime(normalized.mime)}`;

  return {
    ok: true,
    file: {
      uri: asset.uri,
      name,
      type: normalized.mime,
    },
  };
}

async function pickSampleImage() {
  if (Platform.OS === 'web') return pickWebImage();
  return pickNativeImage();
}

// FR-006. Informed consent before photos go to an external AI provider. Declining sends nothing.
function AiConsentPanel({ provider, busy, onAgree, onDecline }) {
  const copy = consentCopy(provider.displayName, provider.country);
  return (
    <View style={styles.consent} accessibilityRole="alert">
      <Text style={styles.sheetTitle}>{copy.title}</Text>
      {copy.points.map((point) => (
        <Text key={point} style={styles.sheetBody}>
          • {point}
        </Text>
      ))}
      <PillButton title={copy.agree} onPress={onAgree} loading={busy} disabled={busy} />
      <Pressable accessibilityRole="button" onPress={onDecline} disabled={busy} style={styles.cancel}>
        <Text style={styles.cancelText}>{copy.decline}</Text>
      </Pressable>
    </View>
  );
}

function AnalysisResult({ view }) {
  if (!view) return null;
  const estimate = view.estimate;
  return (
    <View style={styles.result}>
      <Text style={styles.resultLabel}>{view.heading}</Text>
      {estimate ? (
        <>
          <Text style={styles.resultBody}>
            Estimated body fat: {estimate.bodyFat ?? 'not estimated from these photos'}
          </Text>
          <Text style={styles.resultBody}>Confidence: {estimate.confidence}</Text>
          {estimate.notes ? <Text style={styles.resultBody}>Body composition: {estimate.notes}</Text> : null}
          {estimate.characteristics.length > 0 ? (
            <Text style={styles.resultBody}>Visible characteristics: {estimate.characteristics.join('; ')}</Text>
          ) : null}
          {estimate.unusableViews.length > 0 ? (
            <Text style={styles.resultBody}>Not assessed: {estimate.unusableViews.join('; ')}</Text>
          ) : null}
          {estimate.limitations.map((item) => (
            <Text key={item} style={styles.resultBody}>
              • {item}
            </Text>
          ))}
        </>
      ) : (
        <Text style={styles.resultBody}>{view.summary}</Text>
      )}
    </View>
  );
}

export default function AssessmentScreen() {
  const [assessment, setAssessment] = useState(null);
  const [notice, setNotice] = useState(null);
  const [busy, setBusy] = useState(false);
  const [busyView, setBusyView] = useState(null);
  const [analysis, setAnalysis] = useState(null);
  const [confirmDeletePhotos, setConfirmDeletePhotos] = useState(false);
  // Photo privacy choice opens in a bottom sheet (2026-12-18 redesign).
  const [privacyOpen, setPrivacyOpen] = useState(false);
  // FR-006: real AI (external, consent per analysis) or the simulated fallback.
  const [provider, setProvider] = useState(() => normalizeProvider(null));
  const [consentOpen, setConsentOpen] = useState(false);
  // AI result details open in a sheet so the page stays short.
  const [resultOpen, setResultOpen] = useState(false);
  // Bumped around photo mutations so a focus refresh started while the iOS
  // image picker was open cannot overwrite the post-upload preview state.
  const assessmentEpochRef = useRef(0);

  const signOut = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const applyPhotoState = useCallback((base, photoPayload) => {
    assessmentEpochRef.current = bumpAssessmentEpoch(assessmentEpochRef.current);
    const retention = pickRetentionFields(photoPayload) ?? {};
    const next = {
      ...(base ?? {}),
      bodyAssessmentId: assessmentIdOf(photoPayload) ?? assessmentIdOf(base),
      uploadedViews: photoPayload.uploadedViews ?? photoPayload.UploadedViews ?? [],
      photos: photoPayload.photos ?? photoPayload.Photos ?? [],
      pendingCleanups: photoPayload.pendingCleanups ?? photoPayload.PendingCleanups ?? [],
      estimateSummary: photoPayload.estimateSummary ?? photoPayload.EstimateSummary ?? base?.estimateSummary,
      ...retention,
    };
    setAssessment(next);
    return next;
  }, []);

  const refresh = useCallback(async () => {
    const startedAtEpoch = assessmentEpochRef.current;
    const session = await loadSession();
    if (!session) {
      await signOut();
      return null;
    }
    const [latest, mode] = await Promise.all([
      getLatestBodyAssessment(session.accessToken),
      getBodyAssessmentProvider(session.accessToken),
    ]);
    if (mode.ok) setProvider(normalizeProvider(mode.provider));
    if (latest.unauthorized) {
      await signOut();
      return null;
    }
    if (!latest.ok) {
      setNotice(latest);
      return session;
    }
    if (!shouldAcceptAssessmentRefresh(startedAtEpoch, assessmentEpochRef.current)) {
      return session;
    }
    setAssessment(latest.assessment);
    if (latest.assessment?.estimateSummary) {
      setAnalysis({
        estimateSummary: latest.assessment.estimateSummary,
        isSimulated: latest.assessment.isSimulated,
        uploadedViews: latest.assessment.uploadedViews,
      });
    }
    return session;
  }, [signOut]);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const ensureAssessment = useCallback(async (session) => {
    if (assessmentIdOf(assessment)) return assessment;
    const created = await createBodyAssessment(session.accessToken);
    if (created.unauthorized) {
      await signOut();
      return null;
    }
    if (!created.ok) {
      setNotice(created);
      return null;
    }
    setAssessment(created.assessment);
    return created.assessment;
  }, [assessment, signOut]);

  const onUpload = useCallback(
    async (view) => {
      setNotice(null);
      setBusy(true);
      setBusyView(view);
      const session = await loadSession();
      if (!session) {
        setBusy(false);
        setBusyView(null);
        await signOut();
        return;
      }

      const previous = assessment;
      uploadDiag('upload handler started', { view, platform: Platform.OS });
      const picked = await pickSampleImage();
      if (!picked.ok) {
        setBusy(false);
        setBusyView(null);
        if (!picked.cancelled) {
          setNotice({ kind: 'warning', title: picked.title });
        }
        uploadDiag('upload aborted before fetch', {
          cancelled: Boolean(picked.cancelled),
          title: picked.title ?? null,
        });
        return;
      }

      const current = await ensureAssessment(session);
      if (!current) {
        setBusy(false);
        setBusyView(null);
        uploadDiag('upload aborted before fetch', { reason: 'no-assessment' });
        return;
      }

      const id = assessmentIdOf(current);
      if (!id) {
        setBusy(false);
        setBusyView(null);
        setNotice({
          kind: 'warning',
          title: 'The body assessment could not be identified. Try again.',
          fieldErrors: {},
          errors: [],
        });
        uploadDiag('upload aborted before fetch', { reason: 'missing-assessment-id' });
        return;
      }

      uploadDiag('calling uploadBodyPhoto', {
        view,
        assessmentIdPresent: true,
        fileName: picked.file?.name ?? null,
        fileType: picked.file?.type ?? null,
        hasUri: Boolean(picked.file?.uri),
      });

      // Invalidate any focus refresh started when the picker closed.
      assessmentEpochRef.current = bumpAssessmentEpoch(assessmentEpochRef.current);
      const uploaded = await uploadBodyPhoto(session.accessToken, id, view, picked.file);
      setBusy(false);
      setBusyView(null);
      if (uploaded.unauthorized) {
        await signOut();
        return;
      }
      if (!uploaded.ok) {
        setAssessment(previous ?? current);
        setNotice(uploaded);
        return;
      }

      applyPhotoState(current, uploaded.photo);
      if (uploaded.pendingCleanup || uploaded.complete === false) {
        setNotice({
          kind: 'warning',
          title: `${view} photo uploaded, but cleanup of the previous private Storage object is still pending. Tap Retry cleanup to finish without changing your other views.`,
        });
        return;
      }
      // Success message removed (2026-12-18): no confirmation pop-ups.
    },
    [applyPhotoState, assessment, ensureAssessment, signOut],
  );

  const onRemove = useCallback(
    async (view) => {
      setNotice(null);
      setBusy(true);
      setBusyView(view);
      const session = await loadSession();
      if (!session) {
        setBusy(false);
        setBusyView(null);
        await signOut();
        return;
      }

      const previous = assessment;
      const current = await ensureAssessment(session);
      const id = assessmentIdOf(current);
      if (!id) {
        setBusy(false);
        setBusyView(null);
        return;
      }

      assessmentEpochRef.current = bumpAssessmentEpoch(assessmentEpochRef.current);
      const removed = await removeBodyPhoto(session.accessToken, id, view);
      if (removed.unauthorized) {
        setBusy(false);
        setBusyView(null);
        await signOut();
        return;
      }
      if (!removed.ok) {
        // The removal may have happened even though its reply failed. Reload (read only, never
        // repeating the removal) and report what the server actually holds.
        const latest = await getLatestBodyAssessment(session.accessToken);
        setBusy(false);
        setBusyView(null);
        if (latest.unauthorized) {
          await signOut();
          return;
        }
        const check = afterRemovalFailure(view, id, latest);
        if (check.kind === 'already-removed') {
          setAssessment(latest.assessment);
          setNotice(check.notice);
          return;
        }
        setAssessment(check.kind === 'still-present' ? latest.assessment : previous);
        setNotice(removed);
        return;
      }
      setBusy(false);
      setBusyView(null);

      if (needsRefresh(removed)) {
        // Removed and cleaned up, but the server could not read the assessment back.
        await refresh();
        setNotice({
          kind: 'success',
          title: `${view} photo removed completely from your assessment and private Storage.`,
        });
        return;
      }

      applyPhotoState(current, removed.photo);
      if (removed.pendingCleanup || removed.complete === false) {
        setNotice({
          kind: 'warning',
          title: `${view} was removed from your assessment, but Storage cleanup is still pending. Tap Retry cleanup to finish without changing your other views.`,
        });
        return;
      }
      // Success message removed (2026-12-18): no confirmation pop-ups.
    },
    [applyPhotoState, assessment, ensureAssessment, refresh, signOut],
  );

  const onRetryCleanup = useCallback(
    async (cleanupId, view) => {
      setNotice(null);
      setBusy(true);
      setBusyView(view || 'cleanup');
      const session = await loadSession();
      if (!session) {
        setBusy(false);
        setBusyView(null);
        await signOut();
        return;
      }
      const previous = assessment;
      const current = await ensureAssessment(session);
      const id = assessmentIdOf(current);
      if (!id) {
        setBusy(false);
        setBusyView(null);
        return;
      }

      assessmentEpochRef.current = bumpAssessmentEpoch(assessmentEpochRef.current);
      const retried = await retryBodyPhotoCleanup(session.accessToken, id, cleanupId);
      setBusy(false);
      setBusyView(null);
      if (retried.unauthorized) {
        await signOut();
        return;
      }
      if (!retried.ok) {
        setAssessment(previous);
        setNotice(retried);
        return;
      }

      if (needsRefresh(retried)) {
        await refresh();
        setNotice({
          kind: 'success',
          title: 'Pending Storage cleanup finished.',
        });
        return;
      }

      applyPhotoState(current, retried.photo);
      if (retried.pendingCleanup || retried.complete === false) {
        setNotice({
          kind: 'warning',
          title: 'Storage cleanup is still pending. You can retry again later.',
        });
        return;
      }
      // Success message removed (2026-12-18): no confirmation pop-ups.
    },
    [applyPhotoState, assessment, ensureAssessment, refresh, signOut],
  );

  // FR-006. With an external AI provider, the first tap only opens the consent step; photos are
  // sent only from the consent step's agree button (consent = true for that one request).
  const onAnalyze = useCallback(async (consent = false) => {
    if (busy) return;
    if (provider.external && consent !== true) {
      setNotice(null);
      setConsentOpen(true);
      return;
    }
    setConsentOpen(false);
    setNotice(null);
    setBusy(true);
    setBusyView(null);
    const session = await loadSession();
    if (!session) {
      setBusy(false);
      await signOut();
      return;
    }
    const current = await ensureAssessment(session);
    if (!current) {
      setBusy(false);
      return;
    }
    const result = await analyzeBodyAssessment(session.accessToken, current.bodyAssessmentId, {
      externalAiConsent: consent === true,
      // The version of the consent wording the user just agreed to (the panel shows consentCopy).
      consentVersion: consent === true ? CONSENT_VERSION : null,
    });
    setBusy(false);
    if (result.unauthorized) {
      await signOut();
      return;
    }
    if (result.consentRequired) {
      // The server uses a real provider: ask before anything is sent.
      setProvider((prev) => (prev.external ? prev : normalizeProvider(null)));
      setConsentOpen(true);
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setAnalysis(result.analysis);
    setConfirmDeletePhotos(false);
    setPrivacyOpen(true);
    setAssessment((prev) => ({
      ...(prev ?? current),
      estimateSummary: result.analysis.estimateSummary,
      isSimulated: result.analysis.isSimulated,
      uploadedViews: result.analysis.uploadedViews,
      photoRetentionDecisionRequired: true,
      photoRetentionStatus: 'DecisionRequired',
      photoRetentionChoice: false,
      photoRetentionDecidedAt: null,
    }));
  }, [busy, ensureAssessment, provider.external, signOut]);

  const onRetentionChoice = useCallback(
    async (retainPhotos) => {
      setNotice(null);
      setBusy(true);
      setBusyView(null);
      const session = await loadSession();
      if (!session) {
        setBusy(false);
        await signOut();
        return;
      }
      const current = await ensureAssessment(session);
      if (!current?.bodyAssessmentId) {
        setBusy(false);
        return;
      }
      const result = await setBodyPhotoRetention(
        session.accessToken,
        current.bodyAssessmentId,
        retainPhotos,
      );
      setBusy(false);
      setConfirmDeletePhotos(false);
      setPrivacyOpen(false);
      if (result.unauthorized) {
        await signOut();
        return;
      }
      if (!result.ok) {
        setNotice(result);
        return;
      }
      applyPhotoState(current, result.assessment);
      if (result.pendingCleanup) {
        setNotice({
          kind: 'warning',
          title:
            'Photos were removed from this assessment, but private Storage cleanup is still pending. Use Retry cleanup. Photographs are not fully deleted yet.',
        });
        return;
      }
      // Success message removed (2026-12-18): no confirmation pop-ups.
    },
    [applyPhotoState, ensureAssessment, signOut],
  );

  const uploaded = new Set(assessment?.uploadedViews ?? []);
  const pendingCleanups = assessment?.pendingCleanups ?? assessment?.PendingCleanups ?? [];
  const retention = pickRetentionFields(assessment);
  const status = retention?.photoRetentionStatus ?? null;
  const showRetentionPrompt =
    shouldPromptPhotoRetention(assessment)
    || Boolean(analysis && retention?.photoRetentionDecisionRequired);

  // Photos card, then rows for the result and photo privacy (2026-12-23 redesign).
  const photosDone = uploaded.size > 0;
  const scanDone = Boolean(analysis);
  const privacyDone = status === 'Retained' || status === 'Deleted';
  const privacySummary = {
    Retained: 'Saved in your private storage.',
    Deleted: 'Deleted. Your result is kept.',
    DeletionPending: 'Removal still pending. Use Retry cleanup on the photo.',
  }[status] ?? (showRetentionPrompt ? 'Choose whether to save or delete them.' : 'Save them privately, or delete them and keep only the result.');

  const closePrivacy = () => {
    if (busy) return;
    setPrivacyOpen(false);
    setConfirmDeletePhotos(false);
  };

  const analyzing = busy && !busyView && !privacyOpen && !consentOpen;

  return (
    <ScreenShell
      variant="modern"
      title="Body scan"
      footer={
        analyzing ? (
          <ProcessingState title={analyzingText(provider)} />
        ) : (
          <PillButton
            title={scanDone ? 'Scan again' : analyzeButtonTitle(provider, false)}
            onPress={() => onAnalyze(false)}
            disabled={busy || consentOpen || uploaded.size === 0}
          />
        )
      }
    >
      <View style={scanHero.card}>
        <Svg style={StyleSheet.absoluteFill} viewBox="0 0 360 130" preserveAspectRatio="xMidYMid slice">
          <Defs>
            <LinearGradient id="scanHeroBg" x1="0" y1="0" x2="1" y2="1">
              <Stop offset="0" stopColor="#E4EEDC" />
              <Stop offset="0.6" stopColor="#F2F3EC" />
              <Stop offset="1" stopColor="#ECE6F6" />
            </LinearGradient>
          </Defs>
          <Rect x="0" y="0" width="360" height="130" fill="url(#scanHeroBg)" />
          <Circle cx="298" cy="65" r="56" fill="#FFFFFF" fillOpacity="0.55" />
          <Circle cx="298" cy="65" r="44" fill="none" stroke="#B9A9D9" strokeOpacity="0.5" strokeWidth="1" strokeDasharray="3 5" />
          {/* Simple body outline */}
          <Circle cx="298" cy="32" r="8" fill="#A8C69A" />
          <Path d="M284 46 C 284 42 288 41 298 41 C 308 41 312 42 312 46 L 314 74 L 308 74 L 306 56 L 305 100 L 300 100 L 298 76 L 296 100 L 291 100 L 290 56 L 288 74 L 282 74 Z" fill="#A8C69A" />
          {/* Scan line and measurement ticks */}
          <Line x1="262" y1="62" x2="334" y2="62" stroke="#6B5C8E" strokeOpacity="0.55" strokeWidth="1.5" />
          <Rect x="262" y="56" width="72" height="12" fill="#B9A9D9" fillOpacity="0.18" />
          <Line x1="250" y1="28" x2="250" y2="100" stroke="#8FB27F" strokeWidth="1.2" strokeOpacity="0.8" />
          <Line x1="246" y1="28" x2="254" y2="28" stroke="#8FB27F" strokeWidth="1.2" strokeOpacity="0.8" />
          <Line x1="247" y1="52" x2="253" y2="52" stroke="#8FB27F" strokeWidth="1" strokeOpacity="0.7" />
          <Line x1="247" y1="76" x2="253" y2="76" stroke="#8FB27F" strokeWidth="1" strokeOpacity="0.7" />
          <Line x1="246" y1="100" x2="254" y2="100" stroke="#8FB27F" strokeWidth="1.2" strokeOpacity="0.8" />
          <Circle cx="24" cy="124" r="30" fill="#FFFFFF" fillOpacity="0.4" />
          <Circle cx="206" cy="14" r="3" fill="#B9A9D9" fillOpacity="0.8" />
        </Svg>
        <View style={[scanHero.badge, { top: 14, right: 18, backgroundColor: 'rgba(255,255,255,0.9)' }]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          <Ionicons name="lock-closed" size={13} color="#6B5C8E" />
        </View>
        <View style={[scanHero.badge, { bottom: 14, right: 22, backgroundColor: '#E4EEDC' }]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          <Ionicons name="trending-up" size={14} color={TONES.sage.ink} />
        </View>
        <View style={scanHero.text}>
          <Text style={scanHero.title} accessibilityRole="header">
            Understand your progress
          </Text>
          <Text style={scanHero.subtitle}>Your private AI-powered body scan.</Text>
          <View style={scanHero.chip}>
            <Ionicons name="shield-checkmark" size={11} color={TONES.sage.ink} />
            <Text style={scanHero.chipText}>{provider.external ? 'AI estimate · photos stay private' : 'Simulated demo · photos stay private'}</Text>
          </View>
        </View>
      </View>

      {DEV_TOOLS ? (
        <Text style={styles.hint}>
          Developer: use non-personal sample images. Previews load from private Storage with short-lived signed URLs.
          {Platform.OS !== 'web'
            ? ' On Android, choose an image from your library. The phone talks to the API through the Metro host on port 5228 unless EXPO_PUBLIC_API_URL is set.'
            : ''}
        </Text>
      ) : null}

      <View style={styles.card}>
        <View style={styles.cardHead}>
          <Text style={styles.cardTitle}>Your photos</Text>
          <Text style={[styles.tiny, photosDone && styles.countDone]}>{uploaded.size} of 3 added</Text>
        </View>
        <View>
          <View style={styles.tiles}>
            {VIEWS.map((view) => {
              const pendingForView = pendingCleanups.find((item) => (item.view ?? item.View) === view);
              return (
                <PhotoTile
                  key={view}
                  view={view}
                  uploaded={uploaded.has(view)}
                  previewUrl={previewUrlFor(assessment, view)}
                  working={busy && busyView === view}
                  disabled={busy}
                  onUpload={() => onUpload(view)}
                  onRemove={() => onRemove(view)}
                  onRetryCleanup={
                    pendingForView
                      ? () => onRetryCleanup(pendingForView.cleanupId ?? pendingForView.CleanupId, view)
                      : null
                  }
                />
              );
            })}
          </View>
          <Text style={styles.tiny}>JPEG, PNG or WebP, up to 5 MB each</Text>
        </View>
      </View>

      <CalmRow
        iconName={scanDone ? 'sparkles' : 'sparkles-outline'}
        tone="lavender"
        title={scanDone ? 'Your result' : 'Scan result'}
        subtitle={
          scanDone
            ? describeAnalysis(analysis)?.heading || 'Tap to see your result'
            : photosDone
              ? provider.external
                ? 'Tap Get AI estimate below. You will be asked first.'
                : 'Tap Run scan below. Results are a demo.'
              : 'Add at least one photo first.'
        }
        onPress={scanDone ? () => setResultOpen(true) : undefined}
      />
      <CalmRow
        iconName={privacyDone ? 'lock-closed' : 'lock-closed-outline'}
        tone="blush"
        title="Photo privacy"
        subtitle={privacySummary}
        onPress={
          showRetentionPrompt
            ? () => setPrivacyOpen(true)
            : status === 'Retained'
              ? () => {
                  setConfirmDeletePhotos(true);
                  setPrivacyOpen(true);
                }
              : undefined
        }
      />

      {/* FR-008: comparing two scans moved here from the Compare tab (2026-12-15). */}
      <CalmRow iconName="git-compare-outline" tone="mist" title="Compare scans" subtitle="See how two scans differ" onPress={() => router.push('/assessment/compare')} />

      {notice ? (
        <SoftNote iconName={notice.kind === 'danger' ? 'alert-circle-outline' : 'information-circle-outline'} tone={notice.kind === 'danger' ? 'blush' : notice.kind === 'success' ? 'sage' : 'sand'}>
          {[notice.title, ...(notice.errors ?? [])].filter(Boolean).join(' ')}
        </SoftNote>
      ) : null}

      <Modal visible={privacyOpen} transparent statusBarTranslucent animationType="slide" onRequestClose={closePrivacy}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={closePrivacy} accessibilityRole="button" accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal onAccessibilityEscape={closePrivacy}>
            <View style={styles.sheetHandle} />
            <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetContent} showsVerticalScrollIndicator={false}>
              {!confirmDeletePhotos ? (
                <>
                  <View style={[styles.rowIcon, styles.sheetIcon, { backgroundColor: TONES.blush.bg }]}>
                    <Ionicons name="lock-closed-outline" size={20} color={TONES.blush.ink} />
                  </View>
                  <Text style={styles.sheetTitle}>Your photos</Text>
                  <Text style={styles.sheetBody}>
                    Choose what happens to the Front, Side and Back photos for this scan. Closing the app does not count as consent to keep them.
                  </Text>
                  <SheetChoice
                    icon="cloud-done-outline"
                    tone="sage"
                    title="Save my photos"
                    detail="Kept in your private account storage for this scan only."
                    onPress={() => onRetentionChoice(true)}
                    disabled={busy}
                  />
                  <SheetChoice
                    icon="trash-outline"
                    tone="blush"
                    title="Delete my photos"
                    detail="Removed from private storage. Your result stays."
                    onPress={() => setConfirmDeletePhotos(true)}
                    disabled={busy}
                  />
                </>
              ) : (
                <>
                  <View style={[styles.rowIcon, styles.sheetIcon, { backgroundColor: TONES.blush.bg }]}>
                    <Ionicons name="trash-outline" size={20} color={TONES.blush.ink} />
                  </View>
                  <Text style={styles.sheetTitle}>Delete these photos?</Text>
                  <Text style={styles.sheetBody}>
                    This removes the Front, Side and Back photos from private storage. The scan result is kept. Other scans are not changed.
                  </Text>
                  <PillButton
                    title={busy ? 'Deleting…' : 'Delete photos'}
                    onPress={() => onRetentionChoice(false)}
                    loading={busy}
                    disabled={busy}
                  />
                  <Pressable
                    accessibilityRole="button"
                    onPress={() => (showRetentionPrompt ? setConfirmDeletePhotos(false) : closePrivacy())}
                    disabled={busy}
                    style={styles.cancel}
                  >
                    <Text style={styles.cancelText}>Cancel</Text>
                  </Pressable>
                </>
              )}
              {busy && !confirmDeletePhotos ? <ActivityIndicator color={ui.ink} /> : null}
            </ScrollView>
          </View>
        </View>
      </Modal>

      {/* FR-006: consent before photos go to an external AI provider. Declining sends nothing. */}
      <BottomSheet visible={consentOpen} title="Before we send your photos" onClose={() => (busy ? null : setConsentOpen(false))}>
        <AiConsentPanel provider={provider} busy={busy} onAgree={() => onAnalyze(true)} onDecline={() => setConsentOpen(false)} />
      </BottomSheet>

      <BottomSheet visible={resultOpen && Boolean(analysis)} title="Your result" onClose={() => setResultOpen(false)}>
        <AnalysisResult view={describeAnalysis(analysis)} />
      </BottomSheet>
    </ScreenShell>
  );
}

function PhotoTile({ view, uploaded, previewUrl, working, disabled, onUpload, onRemove, onRetryCleanup }) {
  return (
    <View style={styles.tileWrap}>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={uploaded ? `Replace ${view} photo` : `Upload ${view} photo`}
        onPress={onUpload}
        disabled={disabled}
        style={({ pressed }) => [styles.tile, !uploaded && styles.tileEmpty, pressed && styles.pressed]}
      >
        {uploaded && previewUrl ? (
          <Image
            key={previewUrl}
            source={{ uri: previewUrl }} resizeMethod="resize"
            style={styles.tileImage}
            accessibilityLabel={`${view} photo preview`}
            resizeMode="cover"
          />
        ) : null}
        {uploaded ? (
          <View style={styles.tileLabel}>
            <Ionicons name="checkmark-circle" size={13} color={TONES.sage.ink} />
            <Text style={styles.tileLabelText}>{view}</Text>
          </View>
        ) : (
          <View style={styles.tileEmptyInner}>
            <View style={styles.camera}>
              <Ionicons name="camera-outline" size={20} color={TONES.lavender.ink} />
            </View>
            <Text style={styles.tileTitle}>{view}</Text>
            <Text style={styles.tiny}>{Platform.OS === 'web' ? 'Add photo' : 'From library'}</Text>
          </View>
        )}
        {working ? (
          <View style={styles.tileBusy}>
            <ActivityIndicator color={ui.ink} />
          </View>
        ) : null}
      </Pressable>
      {uploaded ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`Remove ${view} photo`}
          onPress={onRemove}
          disabled={disabled}
          hitSlop={8}
          style={styles.remove}
        >
          <Ionicons name="close" size={13} color={ui.ink} />
        </Pressable>
      ) : null}
      {onRetryCleanup ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`Retry ${view} storage cleanup`}
          onPress={onRetryCleanup}
          disabled={disabled}
          hitSlop={6}
        >
          <Text style={styles.link}>Retry cleanup</Text>
        </Pressable>
      ) : null}
    </View>
  );
}

function SheetChoice({ icon, tone, title, detail, onPress, disabled }) {
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      disabled={disabled}
      style={({ pressed }) => [styles.choice, pressed && styles.pressed, disabled && styles.disabled]}
    >
      <View style={[styles.rowIcon, { backgroundColor: TONES[tone].bg }]}>
        <Ionicons name={icon} size={16} color={TONES[tone].ink} />
      </View>
      <View style={styles.choiceCopy}>
        <Text style={styles.rowTitle}>{title}</Text>
        <Text style={styles.tiny}>{detail}</Text>
      </View>
      <Ionicons name="chevron-forward" size={16} color={ui.muted} />
    </Pressable>
  );
}

const styles = StyleSheet.create({
  hint: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  cardHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 10 },
  cardTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  countDone: { color: ui.sageInk, fontFamily: font.semibold },
  card: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, padding: 14 },
  stepNum: { fontFamily: font.semibold, fontSize: 13, color: ui.muted },
  stepNumActive: { color: ui.card },
  stepTitleIdle: { color: ui.muted },
  tiles: { flexDirection: 'row', gap: 8 },
  tileWrap: { flex: 1, gap: 4 },
  tile: { aspectRatio: 1, borderRadius: 16, overflow: 'hidden', backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  tileEmpty: { borderWidth: 0, backgroundColor: ui.lavender },
  tileImage: { position: 'absolute', top: 0, left: 0, width: '100%', height: '100%' },
  tileEmptyInner: { flex: 1, alignItems: 'center', justifyContent: 'center', gap: 4 },
  camera: { width: 38, height: 38, borderRadius: 19, backgroundColor: ui.lavender, alignItems: 'center', justifyContent: 'center' },
  tileTitle: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  tileLabel: { position: 'absolute', left: 6, bottom: 6, flexDirection: 'row', alignItems: 'center', gap: 4, backgroundColor: ui.card, borderRadius: 999, paddingVertical: 3, paddingHorizontal: 8 },
  tileLabelText: { fontFamily: font.semibold, fontSize: 11, color: ui.ink },
  tileBusy: { position: 'absolute', top: 0, left: 0, right: 0, bottom: 0, alignItems: 'center', justifyContent: 'center', backgroundColor: 'rgba(255,255,255,0.6)' },
  remove: { position: 'absolute', top: 6, right: 6, width: 22, height: 22, borderRadius: 11, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  tiny: { fontFamily: font.regular, fontSize: 11, lineHeight: 16, color: ui.muted },
  result: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  link: { fontFamily: font.semibold, fontSize: 12, color: TONES.blush.ink },
  rowIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  rowTitle: { flex: 1, fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  pressed: { opacity: 0.8 },
  disabled: { opacity: 0.5 },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: { backgroundColor: ui.page, borderTopLeftRadius: 24, borderTopRightRadius: 24, paddingHorizontal: 18, paddingTop: 10, paddingBottom: 24, maxHeight: '85%', width: '100%', maxWidth: 560, alignSelf: 'center' },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 12 },
  sheetScroll: { flexGrow: 0, flexShrink: 1 },
  sheetContent: { gap: 12, paddingBottom: 8 },
  sheetIcon: { width: 44, height: 44, borderRadius: 22 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  sheetBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.inkSoft },
  choice: { flexDirection: 'row', alignItems: 'center', gap: 10, padding: 12, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line },
  choiceCopy: { flex: 1, gap: 2 },
  consent: { gap: 10 },
  resultLabel: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  resultBody: { fontFamily: font.regular, fontSize: 14, lineHeight: 21, color: ui.inkSoft },
  cancel: { alignSelf: 'center', paddingVertical: 8, paddingHorizontal: 16 },
  cancelText: { fontFamily: font.semibold, fontSize: 14, color: ui.inkSoft },
});

// Body scan header only.
const scanHero = StyleSheet.create({
  card: { minHeight: 130, paddingVertical: 12, borderRadius: 24, overflow: 'hidden', justifyContent: 'center', borderWidth: 1, borderColor: 'rgba(94,127,82,0.12)' },
  badge: { position: 'absolute', width: 28, height: 28, borderRadius: 10, alignItems: 'center', justifyContent: 'center', shadowColor: '#000', shadowOpacity: 0.06, shadowRadius: 4, shadowOffset: { width: 0, height: 2 }, elevation: 1 },
  text: { width: '62%', paddingLeft: 18, gap: 5 },
  title: { fontFamily: font.bold, fontSize: 19, lineHeight: 24, color: ui.ink, letterSpacing: -0.4 },
  subtitle: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  chip: { flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 4, marginTop: 2, paddingHorizontal: 9, paddingVertical: 3, borderRadius: 999, backgroundColor: 'rgba(255,255,255,0.85)', borderWidth: 1, borderColor: ui.sage },
  chipText: { flexShrink: 1, fontFamily: font.semibold, fontSize: 10, color: TONES.sage.ink },
});
