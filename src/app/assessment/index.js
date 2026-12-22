import * as ImagePicker from 'expo-image-picker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { Image, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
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
import { InfoNote, TextLink, TextLinks } from '../../components/modern';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { showDevTools } from '../../lib/devFlags';
import {
  bumpAssessmentEpoch,
  shouldAcceptAssessmentRefresh,
} from '../../lib/assessmentStateGate';
import {
  describePhotoRetentionStatus,
  pickRetentionFields,
  shouldPromptPhotoRetention,
} from '../../lib/bodyPhotoRetentionUi';
import {
  CONSENT_VERSION,
  analyzeButtonTitle,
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
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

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
    <View style={styles.retentionPanel} accessibilityRole="alert">
      <Text style={styles.retentionTitle}>{copy.title}</Text>
      {copy.points.map((point) => (
        <Text key={point} style={styles.retentionBody}>
          • {point}
        </Text>
      ))}
      <PrimaryButton title={copy.agree} onPress={onAgree} loading={busy} disabled={busy} showArrow={false} />
      <GhostButton title={copy.decline} onPress={onDecline} disabled={busy} />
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
  // FR-006: real AI (external, consent per analysis) or the simulated fallback.
  const [provider, setProvider] = useState(() => normalizeProvider(null));
  const [consentOpen, setConsentOpen] = useState(false);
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
      setNotice({
        kind: 'success',
        title: `${view} photo uploaded. Preview uses a short-lived private Storage URL.`,
      });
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
      setNotice({
        kind: 'success',
        title: `${view} photo removed completely from your assessment and private Storage.`,
      });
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
      setNotice({
        kind: 'success',
        title: 'Pending Storage cleanup finished.',
      });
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
      setNotice({
        kind: 'success',
        title: retainPhotos
          ? 'Your body assessment photographs were saved in private storage for this assessment.'
          : 'Your body assessment photographs were deleted. The assessment result remains available without the photos.',
      });
    },
    [applyPhotoState, ensureAssessment, signOut],
  );

  const uploaded = new Set(assessment?.uploadedViews ?? []);
  const pendingCleanups = assessment?.pendingCleanups ?? assessment?.PendingCleanups ?? [];
  const retention = pickRetentionFields(assessment);
  const retentionCopy = describePhotoRetentionStatus(retention?.photoRetentionStatus);
  const showRetentionPrompt =
    shouldPromptPhotoRetention(assessment)
    || Boolean(analysis && retention?.photoRetentionDecisionRequired);

  return (
    <ScreenShell variant="modern"
      title="AI Assessment"
      subtitle={
        provider.external
          ? 'Add front, side and back photos for an AI estimate.'
          : 'Add front, side and back photos for a simulated demo.'
      }
      onBack={() => router.back()}
    >
      {provider.external ? (
        <InfoNote
          title="AI estimate, not a medical measurement"
          details={[
            'An external AI service estimates body composition and visible characteristics from your photos, only after you agree each time. Estimates can be inaccurate and are not a diagnosis or a clinical or laboratory measurement.',
            'For best results: good light, plain background, fitted clothing, whole body in frame. Photos up to 5 MB · JPEG, PNG or WebP.',
          ]}
        />
      ) : (
        <InfoNote
          title="Simulated demo, not a real body analysis"
          details={[
            'Results are simulated demonstrations only. Photos are not medically or nutritionally analyzed. Personalized nutrition guidance should come from your profile and questionnaires.',
            'Photos up to 5 MB · JPEG, PNG or WebP.',
          ]}
        />
      )}

      {/* FR-008: comparing two scans moved here from the Compare tab (2026-12-15). */}
      <TextLinks>
        <TextLink title="Compare scans" icon="git-compare-outline" onPress={() => router.push('/assessment/compare')} />
      </TextLinks>

      {DEV_TOOLS ? (
        <Text style={styles.hint}>
          Developer: use non-personal sample images. Previews load from private Storage with short-lived signed URLs.
          {Platform.OS !== 'web'
            ? ' On Android, choose an image from your library. The phone talks to the API through the Metro host on port 5228 unless EXPO_PUBLIC_API_URL is set.'
            : ''}
        </Text>
      ) : null}

      {pendingCleanups.length > 0 ? (
        <MessageBox
          kind="warning"
          title="One or more private Storage objects still need cleanup after a photo remove. Use Retry cleanup on the affected view. Other views are unchanged."
        />
      ) : null}

      <View style={styles.views}>
        {VIEWS.map((view) => {
          const previewUrl = previewUrlFor(assessment, view);
          const hasUpload = uploaded.has(view);
          const pendingForView = pendingCleanups.find(
            (item) => (item.view ?? item.View) === view,
          );
          return (
            <View
              key={view}
              style={[styles.viewCard, hasUpload && styles.viewCardDone]}
            >
              <View style={styles.viewHeader}>
                <View style={styles.viewCopy}>
                  <Text style={styles.viewTitle}>{view}</Text>
                  <Text style={styles.viewStatus}>
                    {hasUpload
                      ? previewUrl
                        ? 'Uploaded'
                        : 'Uploaded (preview unavailable)'
                      : Platform.OS === 'web'
                        ? 'Choose sample image'
                        : 'Choose from library'}
                  </Text>
                </View>
                {previewUrl ? (
                  <Image
                    key={previewUrl}
                    source={{ uri: previewUrl }}
                    style={styles.preview}
                    accessibilityLabel={`${view} photo preview`}
                    resizeMode="cover"
                  />
                ) : (
                  <View style={styles.previewPlaceholder} />
                )}
              </View>

              <View style={styles.viewActions}>
                <Pressable
                  disabled={busy}
                  onPress={() => onUpload(view)}
                  style={({ pressed }) => [styles.actionButton, pressed && { opacity: 0.85 }]}
                  accessibilityRole="button"
                  accessibilityLabel={hasUpload ? `Replace ${view} photo` : `Upload ${view} photo`}
                >
                  <Text style={styles.actionText}>
                    {busy && busyView === view ? 'Working…' : hasUpload ? 'Replace' : 'Upload'}
                  </Text>
                </Pressable>
                {hasUpload ? (
                  <Pressable
                    disabled={busy}
                    onPress={() => onRemove(view)}
                    style={({ pressed }) => [styles.actionButton, styles.removeButton, pressed && { opacity: 0.85 }]}
                    accessibilityRole="button"
                    accessibilityLabel={`Remove ${view} photo`}
                  >
                    <Text style={styles.actionText}>
                      {busy && busyView === view ? 'Working…' : 'Remove'}
                    </Text>
                  </Pressable>
                ) : null}
                {pendingForView ? (
                  <Pressable
                    disabled={busy}
                    onPress={() =>
                      onRetryCleanup(
                        pendingForView.cleanupId ?? pendingForView.CleanupId,
                        view,
                      )
                    }
                    style={({ pressed }) => [styles.actionButton, pressed && { opacity: 0.85 }]}
                    accessibilityRole="button"
                    accessibilityLabel={`Retry ${view} storage cleanup`}
                  >
                    <Text style={styles.actionText}>
                      {busy && busyView === view ? 'Working…' : 'Retry cleanup'}
                    </Text>
                  </Pressable>
                ) : null}
              </View>
            </View>
          );
        })}
      </View>

      <PrimaryButton
        title={analyzeButtonTitle(provider, busy)}
        onPress={() => onAnalyze(false)}
        loading={busy}
        disabled={busy || consentOpen || uploaded.size === 0}
        showArrow={false}
      />

      {consentOpen ? <AiConsentPanel provider={provider} busy={busy} onAgree={() => onAnalyze(true)} onDecline={() => setConsentOpen(false)} /> : null}

      {analysis ? <AnalysisResult view={describeAnalysis(analysis)} /> : null}

      {retentionCopy ? (
        <MessageBox
          kind={retentionCopy.kind}
          title={retentionCopy.title}
          errors={[retentionCopy.body]}
        />
      ) : null}

      {showRetentionPrompt ? (
        <View style={styles.retentionPanel}>
          <Text style={styles.retentionTitle}>Body photo privacy</Text>
          <Text style={styles.retentionBody}>
            Choose what happens to the Front, Side, and Back photographs for this assessment.
            Closing the app does not count as consent to keep them.
          </Text>
          {!confirmDeletePhotos ? (
            <>
              <PrimaryButton
                title={busy ? 'Working…' : 'Save my photos'}
                onPress={() => onRetentionChoice(true)}
                loading={busy}
                disabled={busy}
                showArrow={false}
              />
              <Text style={styles.retentionDetail}>
                Keep these photographs in your private account storage for this assessment only.
              </Text>
              <GhostButton
                title="Delete my photos"
                onPress={() => setConfirmDeletePhotos(true)}
                disabled={busy}
                tint={colors.pink}
              />
              <Text style={styles.retentionDetail}>
                Remove these photographs from private Storage. The assessment result stays available without the photos.
              </Text>
            </>
          ) : (
            <View style={styles.confirmDelete}>
              <MessageBox
                kind="warning"
                title="Delete photographs for this assessment?"
                errors={[
                  'This removes the Front, Side, and Back photographs from private Storage. The assessment summary is kept. Other assessments are not changed.',
                ]}
              />
              <PrimaryButton
                title={busy ? 'Deleting…' : 'Confirm delete photos'}
                onPress={() => onRetentionChoice(false)}
                loading={busy}
                disabled={busy}
                showArrow={false}
              />
              <GhostButton
                title="Cancel"
                onPress={() => setConfirmDeletePhotos(false)}
                disabled={busy}
                tint={colors.blue}
              />
            </View>
          )}
        </View>
      ) : null}

      {retention?.photoRetentionStatus === 'Retained' ? (
        <GhostButton
          title="Delete retained photos"
          onPress={() => setConfirmDeletePhotos(true)}
          disabled={busy}
          tint={colors.pink}
        />
      ) : null}

      {confirmDeletePhotos && retention?.photoRetentionStatus === 'Retained' ? (
        <View style={styles.confirmDelete}>
          <MessageBox
            kind="warning"
            title="Delete previously saved photographs?"
            errors={[
              'These photographs will be removed from private Storage. The assessment result remains.',
            ]}
          />
          <PrimaryButton
            title={busy ? 'Deleting…' : 'Confirm delete photos'}
            onPress={() => onRetentionChoice(false)}
            loading={busy}
            disabled={busy}
            showArrow={false}
          />
          <GhostButton
            title="Cancel"
            onPress={() => setConfirmDeletePhotos(false)}
            disabled={busy}
            tint={colors.blue}
          />
        </View>
      ) : null}

      {notice ? <MessageBox {...notice} /> : null}
    </ScreenShell>
  );
}

const styles = calmSheet({
  hint: {
    marginTop: 12,
    color: colors.muted,
    fontSize: 14,
    lineHeight: 20,
  },
  views: {
    marginTop: 16,
    gap: 10,
  },
  viewCard: {
    backgroundColor: colors.lavender,
    borderRadius: radius.tile,
    padding: 16,
  },
  viewCardDone: {
    backgroundColor: colors.green,
  },
  viewHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
  },
  viewCopy: {
    flex: 1,
    minWidth: 0,
  },
  viewTitle: {
    fontSize: 16,
    fontWeight: '700',
    color: colors.buttonText,
  },
  viewStatus: {
    marginTop: 4,
    fontSize: 13,
    color: colors.muted,
  },
  preview: {
    width: 72,
    height: 72,
    borderRadius: radius.tile,
    backgroundColor: colors.white,
  },
  previewPlaceholder: {
    width: 72,
    height: 72,
    borderRadius: radius.tile,
    backgroundColor: 'rgba(255,255,255,0.35)',
  },
  viewActions: {
    marginTop: 12,
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  actionButton: {
    paddingVertical: 8,
    paddingHorizontal: 12,
    borderRadius: radius.tile,
    backgroundColor: 'rgba(255,255,255,0.55)',
  },
  removeButton: {
    backgroundColor: 'rgba(255,255,255,0.35)',
  },
  actionText: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.buttonText,
  },
  result: {
    marginTop: 16,
    backgroundColor: colors.yellow,
    borderRadius: radius.tile,
    padding: 16,
  },
  resultLabel: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.warning,
    marginBottom: 8,
  },
  resultBody: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.text,
  },
  retentionPanel: {
    marginTop: 16,
    backgroundColor: colors.peach,
    borderRadius: radius.card,
    padding: 16,
    gap: 10,
  },
  retentionTitle: {
    fontSize: 17,
    fontWeight: '700',
    color: colors.text,
  },
  retentionBody: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  retentionDetail: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.muted,
  },
  confirmDelete: {
    gap: 10,
  },
});
