import * as ImagePicker from 'expo-image-picker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Image, Modal, Platform, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  analyzeBodyAssessment,
  createBodyAssessment,
  getLatestBodyAssessment,
  removeBodyPhoto,
  retryBodyPhotoCleanup,
  setBodyPhotoRetention,
  uploadBodyPhoto,
} from '../../api/bodyAssessment';
import { ScreenShell } from '../../components/ScreenShell';
import { PillButton, TONES } from '../../components/modern';
import { MessageBox } from '../../components/ui';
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
  mimeFromName,
  normalizeNativePickMime,
} from '../../lib/nativePickMime';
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

export default function AssessmentScreen() {
  const [assessment, setAssessment] = useState(null);
  const [notice, setNotice] = useState(null);
  const [busy, setBusy] = useState(false);
  const [busyView, setBusyView] = useState(null);
  const [analysis, setAnalysis] = useState(null);
  const [confirmDeletePhotos, setConfirmDeletePhotos] = useState(false);
  // Photo privacy choice opens in a bottom sheet (2026-12-18 redesign).
  const [privacyOpen, setPrivacyOpen] = useState(false);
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
    const latest = await getLatestBodyAssessment(session.accessToken);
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
      setBusy(false);
      setBusyView(null);
      if (removed.unauthorized) {
        await signOut();
        return;
      }
      if (!removed.ok) {
        setAssessment(previous);
        setNotice(removed);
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
    [applyPhotoState, assessment, ensureAssessment, signOut],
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
    [applyPhotoState, assessment, ensureAssessment, signOut],
  );

  const onAnalyze = useCallback(async () => {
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
    const result = await analyzeBodyAssessment(session.accessToken, current.bodyAssessmentId);
    setBusy(false);
    if (result.unauthorized) {
      await signOut();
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
  }, [ensureAssessment, signOut]);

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

  // Steps (2026-12-18 redesign): 1 photos, 2 scan, 3 photo privacy.
  const photosDone = uploaded.size > 0;
  const scanDone = Boolean(analysis);
  const privacyDone = status === 'Retained' || status === 'Deleted';
  const activeStep = !photosDone ? 1 : !scanDone ? 2 : !privacyDone ? 3 : 0;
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

  return (
    <ScreenShell
      variant="modern"
      title="Body scan"
      onBack={() => router.back()}
      footer={
        <PillButton
          title={busy && !busyView && !privacyOpen ? 'Scanning…' : scanDone ? 'Run scan again' : 'Run scan'}
          onPress={onAnalyze}
          loading={busy && !busyView && !privacyOpen}
          disabled={busy || uploaded.size === 0}
        />
      }
    >
      <View style={styles.hero}>
        <View style={styles.heroIcon}>
          <Ionicons name="scan" size={26} color={TONES.lavender.ink} />
        </View>
        <View style={styles.heroCopy}>
          <Text style={styles.heroTitle}>Your body scan</Text>
          <Text style={styles.heroMeta}>Simulated demo · photos stay private</Text>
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
        <Step n={1} title="Add your photos" done={photosDone} active={activeStep === 1}>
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
          <Text style={styles.tiny}>
            {uploaded.size} of 3 added · JPEG, PNG or WebP up to 5 MB
          </Text>
        </Step>
        <View style={styles.stepLine} />
        <Step n={2} title="Run the scan" done={scanDone} active={activeStep === 2}>
          {analysis?.estimateSummary ? (
            <Text style={styles.result}>{analysis.estimateSummary}</Text>
          ) : (
            <Text style={styles.tiny}>Ready once at least one photo is added. Results are a demo, not a real body analysis.</Text>
          )}
        </Step>
        <View style={styles.stepLine} />
        <Step n={3} title="Choose what happens to your photos" done={privacyDone} active={activeStep === 3}>
          <Text style={styles.tiny}>{privacySummary}</Text>
          {showRetentionPrompt ? (
            <Pressable
              accessibilityRole="button"
              onPress={() => setPrivacyOpen(true)}
              disabled={busy}
              style={({ pressed }) => [styles.smallPill, pressed && styles.pressed]}
            >
              <Text style={styles.smallPillText}>Choose</Text>
            </Pressable>
          ) : status === 'Retained' ? (
            <Pressable
              accessibilityRole="button"
              onPress={() => {
                setConfirmDeletePhotos(true);
                setPrivacyOpen(true);
              }}
              disabled={busy}
              hitSlop={6}
            >
              <Text style={styles.link}>Delete saved photos</Text>
            </Pressable>
          ) : null}
        </Step>
      </View>

      {/* FR-008: comparing two scans moved here from the Compare tab (2026-12-15). */}
      <Pressable
        accessibilityRole="button"
        onPress={() => router.push('/assessment/compare')}
        style={({ pressed }) => [styles.linkRow, pressed && styles.pressed]}
      >
        <View style={[styles.rowIcon, { backgroundColor: TONES.mist.bg }]}>
          <Ionicons name="git-compare-outline" size={16} color={TONES.mist.ink} />
        </View>
        <Text style={styles.rowTitle}>Compare scans</Text>
        <Ionicons name="chevron-forward" size={16} color={ui.muted} />
      </Pressable>

      {notice ? <MessageBox {...notice} /> : null}

      <Modal visible={privacyOpen} transparent animationType="slide" onRequestClose={closePrivacy}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={closePrivacy} accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal>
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
    </ScreenShell>
  );
}

function Step({ n, title, done, active, children }) {
  return (
    <View style={styles.step}>
      <View style={[styles.stepDot, done && styles.stepDone, active && styles.stepActive]}>
        {done ? (
          <Ionicons name="checkmark" size={14} color={TONES.sage.ink} />
        ) : (
          <Text style={[styles.stepNum, active && styles.stepNumActive]}>{n}</Text>
        )}
      </View>
      <View style={styles.stepBody}>
        <Text style={[styles.stepTitle, !done && !active && styles.stepTitleIdle]}>{title}</Text>
        {children}
      </View>
    </View>
  );
}

// One photo: tap an empty tile to add, a filled one to replace; × removes.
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
            source={{ uri: previewUrl }}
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
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.lavender, borderRadius: 24, paddingHorizontal: 16, paddingVertical: 14 },
  heroIcon: { width: 52, height: 52, borderRadius: 26, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  heroCopy: { flex: 1, gap: 2 },
  heroTitle: { fontFamily: font.bold, fontSize: 18, color: ui.ink },
  heroMeta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  card: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, padding: 14 },
  step: { flexDirection: 'row', gap: 12 },
  stepDot: { width: 28, height: 28, borderRadius: 14, borderWidth: 1.5, borderColor: ui.lineStrong, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  stepDone: { backgroundColor: ui.sage, borderColor: ui.sageTrack },
  stepActive: { backgroundColor: ui.ink, borderColor: ui.ink },
  stepNum: { fontFamily: font.semibold, fontSize: 13, color: ui.muted },
  stepNumActive: { color: ui.card },
  stepBody: { flex: 1, gap: 8, paddingTop: 4 },
  stepTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  stepTitleIdle: { color: ui.muted },
  stepLine: { width: 1.5, height: 14, backgroundColor: ui.line, marginLeft: 13, marginVertical: 4 },
  tiles: { flexDirection: 'row', gap: 8 },
  tileWrap: { flex: 1, gap: 4 },
  tile: { aspectRatio: 0.78, borderRadius: 16, overflow: 'hidden', backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  tileEmpty: { borderStyle: 'dashed', borderWidth: 1.5, borderColor: ui.lineStrong, backgroundColor: ui.card },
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
  smallPill: { alignSelf: 'flex-start', borderRadius: 999, backgroundColor: ui.ink, paddingVertical: 7, paddingHorizontal: 16 },
  smallPillText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  linkRow: { flexDirection: 'row', alignItems: 'center', gap: 10, padding: 12, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line },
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
  cancel: { alignSelf: 'center', paddingVertical: 8, paddingHorizontal: 16 },
  cancelText: { fontFamily: font.semibold, fontSize: 14, color: ui.inkSoft },
});
