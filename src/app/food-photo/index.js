import * as ImagePicker from 'expo-image-picker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import {
  ActionSheetIOS,
  ActivityIndicator,
  Alert,
  Image,
  Platform,
  Pressable,
  StyleSheet,
  Text,
  View,
} from 'react-native';
import {
  analyzeFoodPhoto,
  confirmFoodPhotoAnalysis,
  correctFoodPhotoItems,
  getFoodPhotoAccess,
  getFoodPhotoAnalysis,
  listFoodPhotoAnalyses,
} from '../../api/foodPhoto';
import { ScreenShell } from '../../components/ScreenShell';
import { Chip, InfoNote, PillButton, TextLink, TextLinks } from '../../components/modern';
import { Field, MessageBox } from '../../components/ui';
import {
  IMAGE_SOURCES,
  IMAGE_SOURCE_LABELS,
  IMAGE_SOURCE_OPTIONS,
  analyzeEnabled,
  choosePhotoButtonTitle,
  mapImagePickerResult,
  normalizeImageSourceChoice,
  permissionDeniedMessage,
  pickerFailedMessage,
  resolvePickedAsset,
} from '../../lib/foodPhotoPick';
import {
  canAnalyze,
  canConfirm,
  canCorrect,
  canSaveCorrections,
  allowanceChip,
  analysisTotals,
  correctionDraftsAreDirty,
  describeConfirmState,
  draftsFromAnalysis,
  formatMacro,
  historyStatusChip,
  portionPresets,
  limitReachedNotice,
  stepGrams,
  subscriptionPrompt,
  validateCorrectionDrafts,
} from '../../lib/foodPhotoUi';
import { normalizeNativePickMime } from '../../lib/nativePickMime';
import { describeUri } from '../../lib/uploadErrorDiag';
import { clearSession, loadSession } from '../../session';
import { font, ui, uiRadius } from '../../theme';
import { showDevTools } from '../../lib/devFlags';

function diagAnalyze(message, detail) {
  if (detail === undefined) console.log(`[fr024-analyze] ${message}`);
  else console.log(`[fr024-analyze] ${message}`, detail);
}

export default function FoodPhotoScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [busy, setBusy] = useState(false);
  const [confirmBusy, setConfirmBusy] = useState(false);
  const [correctBusy, setCorrectBusy] = useState(false);
  const [notice, setNotice] = useState(null);
  const [picked, setPicked] = useState(null);
  const [drafts, setDrafts] = useState([]);
  const [draftErrors, setDraftErrors] = useState({});
  // Redesign (2026-12-08): show the start (snap a photo) or the estimate; edit one food at a time.
  const [startView, setStartView] = useState(true);
  const [editingIndex, setEditingIndex] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      router.replace('/sign-in?expired=1');
      return;
    }
    setState({ status: 'loading' });
    setNotice(null);
    const accessResult = await getFoodPhotoAccess(session.accessToken);
    if (accessResult.unauthorized) {
      await expired();
      return;
    }
    if (!accessResult.ok) {
      setState({ status: 'error', message: accessResult });
      return;
    }

    const listed = await listFoodPhotoAnalyses(session.accessToken);
    if (listed.unauthorized) {
      await expired();
      return;
    }

    let analysis = null;
    if (listed.ok && listed.analyses[0]?.analysisId) {
      const latest = await getFoodPhotoAnalysis(session.accessToken, listed.analyses[0].analysisId);
      if (latest.unauthorized) {
        await expired();
        return;
      }
      if (latest.ok) analysis = latest.analysis;
    }

    setDrafts(draftsFromAnalysis(analysis));
    setDraftErrors({});
    setEditingIndex(null);
    // Open on the estimate when the latest photo still waits to be logged.
    setStartView(!(analysis && analysis.status === 'PendingConfirmation'));
    setState({
      status: 'ready',
      session,
      access: analysis?.access ?? accessResult.access,
      analysis,
      history: listed.ok ? listed.analyses : [],
    });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const applyPickedAsset = (asset) => {
    const resolved = resolvePickedAsset(asset, {
      platformOS: Platform.OS,
      normalizeMime: normalizeNativePickMime,
    });
    if (!resolved.ok) {
      setNotice({ kind: 'warning', title: resolved.title });
      return;
    }
    setPicked(resolved.picked);
    setNotice(null);
    void analyze(resolved.picked);
  };

  const captureOrSelectPhoto = async (rawSource) => {
    const source = normalizeImageSourceChoice(rawSource);
    if (!source) return;

    try {
      if (source === IMAGE_SOURCES.camera) {
        const permission = await ImagePicker.requestCameraPermissionsAsync();
        if (!permission.granted) {
          setNotice({ kind: 'warning', title: permissionDeniedMessage(IMAGE_SOURCES.camera) });
          return;
        }
        const result = await ImagePicker.launchCameraAsync({
          mediaTypes: ['images'],
          quality: 0.85,
          cameraType: ImagePicker.CameraType?.back ?? undefined,
        });
        const mapped = mapImagePickerResult(result, IMAGE_SOURCES.camera);
        if (mapped.kind === 'canceled' || mapped.kind === 'empty') return;
        if (mapped.kind === 'error') {
          setNotice({ kind: 'warning', title: mapped.title });
          return;
        }
        applyPickedAsset(mapped.asset);
        return;
      }

      const permission = await ImagePicker.requestMediaLibraryPermissionsAsync();
      if (!permission.granted) {
        setNotice({ kind: 'warning', title: permissionDeniedMessage(IMAGE_SOURCES.gallery) });
        return;
      }
      const result = await ImagePicker.launchImageLibraryAsync({
        mediaTypes: ['images'],
        quality: 0.85,
        preferredAssetRepresentationMode:
          ImagePicker.UIImagePickerPreferredAssetRepresentationMode?.Compatible ?? undefined,
      });
      const mapped = mapImagePickerResult(result, IMAGE_SOURCES.gallery);
      if (mapped.kind === 'canceled' || mapped.kind === 'empty') return;
      if (mapped.kind === 'error') {
        setNotice({ kind: 'warning', title: mapped.title });
        return;
      }
      applyPickedAsset(mapped.asset);
    } catch {
      setNotice({ kind: 'warning', title: pickerFailedMessage(source) });
    }
  };

  const pickPhoto = () => {
    if (busy || confirmBusy || correctBusy) return;

    if (Platform.OS === 'ios') {
      ActionSheetIOS.showActionSheetWithOptions(
        {
          options: [
            ...IMAGE_SOURCE_OPTIONS.map((item) => item.label),
            IMAGE_SOURCE_LABELS.cancel,
          ],
          cancelButtonIndex: IMAGE_SOURCE_OPTIONS.length,
          userInterfaceStyle: 'light',
        },
        (buttonIndex) => {
          const choice = IMAGE_SOURCE_OPTIONS[buttonIndex]?.id;
          if (choice) void captureOrSelectPhoto(choice);
        },
      );
      return;
    }

    Alert.alert('Add photos', 'Take a new photo or pick one from your library.', [
      {
        text: IMAGE_SOURCE_LABELS.camera,
        onPress: () => {
          void captureOrSelectPhoto(IMAGE_SOURCES.camera);
        },
      },
      {
        text: IMAGE_SOURCE_LABELS.gallery,
        onPress: () => {
          void captureOrSelectPhoto(IMAGE_SOURCES.gallery);
        },
      },
      { text: IMAGE_SOURCE_LABELS.cancel, style: 'cancel' },
    ]);
  };

  const analyze = async (photoArg) => {
    const photo = photoArg ?? picked;
    diagAnalyze('button pressed', {
      status: state.status,
      busy,
      hasPicked: Boolean(photo),
      canAnalyze: canAnalyze(state.access),
      platform: Platform.OS,
      picked: photo
        ? {
            ...describeUri(photo.uri),
            mimeType: photo.mimeType || null,
            namePresent: Boolean(photo.name),
            hasWebFile: Boolean(photo.webFile),
          }
        : null,
    });
    if (state.status !== 'ready' || busy || !photo) {
      diagAnalyze('early return before upload', {
        reason:
          state.status !== 'ready' ? 'not-ready' : busy ? 'busy' : !photo ? 'no-photo' : 'unknown',
      });
      return;
    }
    if (!canAnalyze(state.access)) {
      diagAnalyze('blocked by entitlement', {
        planCode: state.access?.planCode ?? null,
        remaining: state.access?.remaining ?? null,
      });
      setNotice({ kind: 'warning', ...subscriptionPrompt(state.access) });
      return;
    }
    setBusy(true);
    setNotice(null);
    diagAnalyze('calling analyzeFoodPhoto');
    const result = await analyzeFoodPhoto(state.session.accessToken, photo);
    setBusy(false);
    diagAnalyze('analyzeFoodPhoto finished', {
      ok: Boolean(result.ok),
      unauthorized: Boolean(result.unauthorized),
      subscriptionRequired: Boolean(result.subscriptionRequired),
      providerUnavailable: Boolean(result.providerUnavailable),
      kind: result.kind || null,
      title: result.title || null,
    });
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      // FR-083: a refused analysis stays refused; the notice offers the Premium screen.
      setNotice(result.subscriptionRequired ? limitReachedNotice(result) : result);
      if (result.subscriptionRequired) {
        setState((current) => ({
          ...current,
          access: { ...current.access, canAnalyze: false, remaining: 0 },
        }));
      }
      return;
    }
    setPicked(null);
    setDrafts(draftsFromAnalysis(result.analysis));
    setDraftErrors({});
    setEditingIndex(null);
    setStartView(false);
    setState((current) => ({
      ...current,
      access: result.analysis.access,
      analysis: result.analysis,
      history: [
        {
          analysisId: result.analysis.analysisId,
          createdAt: result.analysis.createdAt,
          status: result.analysis.status,
          itemCount: result.analysis.items.length,
          preview: result.analysis.items[0]?.description ?? null,
        },
        ...current.history.filter((item) => item.analysisId !== result.analysis.analysisId),
      ],
    }));
  };

  const updateDraft = (index, patch) => {
    setDrafts((current) => current.map((item, i) => (i === index ? { ...item, ...patch } : item)));
  };

  const saveCorrections = async () => {
    if (state.status !== 'ready' || busy || confirmBusy || correctBusy || !canCorrect(state.analysis)) {
      return;
    }
    const validated = validateCorrectionDrafts(drafts);
    setDraftErrors(validated.errors);
    if (!validated.ok) {
      setNotice({ kind: 'warning', title: 'Fix the food name and portion before saving.' });
      return;
    }
    setCorrectBusy(true);
    setNotice(null);
    const result = await correctFoodPhotoItems(
      state.session.accessToken,
      state.analysis.analysisId,
      validated.payload,
    );
    setCorrectBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setDrafts(draftsFromAnalysis(result.analysis));
    setDraftErrors({});
    setEditingIndex(null);
    setState((current) => ({
      ...current,
      access: result.analysis.access ?? current.access,
      analysis: result.analysis,
      history: current.history.map((item) =>
        item.analysisId === result.analysis.analysisId
          ? {
              ...item,
              itemCount: result.analysis.items.length,
              preview: result.analysis.items[0]?.description ?? item.preview,
            }
          : item,
      ),
    }));
  };

  const confirm = async () => {
    if (
      state.status !== 'ready' ||
      busy ||
      confirmBusy ||
      correctBusy ||
      !canConfirm(state.analysis) ||
      correctionDraftsAreDirty(state.analysis, drafts)
    ) {
      return;
    }
    setConfirmBusy(true);
    setNotice(null);
    const result = await confirmFoodPhotoAnalysis(state.session.accessToken, state.analysis.analysisId);
    setConfirmBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setNotice({
      kind: 'success',
      title: 'Added to today\'s food log.',
    });
    setStartView(true);
    setState((current) => ({
      ...current,
      access: result.analysis.access ?? current.access,
      analysis: result.analysis,
      history: current.history.map((item) =>
        item.analysisId === result.analysis.analysisId
          ? {
              ...item,
              status: result.analysis.status,
              itemCount: result.analysis.items.length,
              preview: result.analysis.items[0]?.description ?? item.preview,
            }
          : item,
      ),
    }));
  };

  // Recent list: open an earlier analysis to review or log it.
  const openAnalysis = async (analysisId) => {
    if (busy || confirmBusy || correctBusy || !analysisId) return;
    setNotice(null);
    const result = await getFoodPhotoAnalysis(state.session.accessToken, analysisId);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setDrafts(draftsFromAnalysis(result.analysis));
    setDraftErrors({});
    setEditingIndex(null);
    setState((current) => ({ ...current, analysis: result.analysis }));
    setStartView(false);
  };

  const startOver = () => {
    if (busy || confirmBusy || correctBusy) return;
    setPicked(null);
    setEditingIndex(null);
    setNotice(null);
    setStartView(true);
  };

  const cancelEdit = () => {
    setDrafts(draftsFromAnalysis(state.analysis));
    setDraftErrors({});
    setEditingIndex(null);
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" title="Food photo" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Food photo" onBack={back}>
        <MessageBox {...state.message} />
        <PillButton light title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  const prompt = subscriptionPrompt(state.access);
  const chip = allowanceChip(state.access);
  const lockedOut = !canAnalyze(state.access);
  const anyBusy = busy || confirmBusy || correctBusy;
  const analysis = state.analysis;
  const showEstimate = !startView && analysis && !busy;
  const headerTitle = <Text style={styles.headerTitle}>Food photo</Text>;
  const headerRight = showEstimate ? (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel="New photo"
      onPress={startOver}
      disabled={anyBusy}
      hitSlop={8}
      style={({ pressed }) => [styles.headerButton, pressed && { opacity: 0.7 }]}
    >
      <Ionicons name="camera-outline" size={18} color={ui.ink} />
    </Pressable>
  ) : chip ? (
    <Chip label={chip} tone="lavender" />
  ) : null;

  return (
    <ScreenShell variant="modern" onBack={back} topTitle={headerTitle} right={headerRight}>
      {!state.access.providerConfigured ? (
        <MessageBox
          kind="warning"
          title="Live food photo analysis isn't available right now."
          errors={
            showDevTools()
              ? ['Developer: configure NutritionAssistant or FoodPhotoAnalysis credentials on the server.']
              : []
          }
        />
      ) : null}
      {notice ? (
        <MessageBox
          kind={notice.kind}
          title={notice.title}
          errors={notice.errors || (notice.body ? [notice.body] : [])}
        />
      ) : null}
      {notice?.premiumAction && !(prompt && lockedOut && !busy && !showEstimate) ? (
        <TextLinks>
          <TextLink title={notice.premiumAction.title} onPress={() => router.push(notice.premiumAction.route)} />
        </TextLinks>
      ) : null}

      {busy ? (
        // Analyzing: the chosen photo with a spinner.
        <View style={styles.analyzing}>
          {picked ? <Image source={{ uri: picked.uri }} style={styles.photo} accessibilityLabel="Your food photo" /> : null}
          <View style={styles.analyzingRow}>
            <ActivityIndicator color={ui.sageInk} />
            <Text style={styles.analyzingText}>Analyzing your meal…</Text>
          </View>
        </View>
      ) : showEstimate ? (
        renderEstimate(analysis)
      ) : (
        renderStart()
      )}
    </ScreenShell>
  );

  // Step 1: snap or choose a photo; recent analyses underneath.
  function renderStart() {
    return (
      <>
        {prompt && lockedOut ? (
          <>
            <MessageBox kind="warning" title={prompt.title} errors={prompt.body ? [prompt.body] : []} />
            {/* FR-083: opens the existing Premium screen only; the photo picker stays disabled. */}
            <TextLinks>
              <TextLink title={prompt.premiumAction.title} onPress={() => router.push(prompt.premiumAction.route)} />
            </TextLinks>
          </>
        ) : null}
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={choosePhotoButtonTitle(Boolean(picked))}
          onPress={pickPhoto}
          disabled={anyBusy || lockedOut}
          style={({ pressed }) => [styles.dropZone, pressed && { opacity: 0.85 }, lockedOut && { opacity: 0.6 }]}
        >
          <View style={styles.dropIcon}>
            <Ionicons name="camera-outline" size={28} color={ui.blushInk} />
          </View>
          <Text style={styles.dropTitle}>Snap your meal</Text>
          <Text style={styles.dropBody}>We'll estimate the foods and nutrition. Nothing is logged until you confirm.</Text>
        </Pressable>
        <View style={styles.sourceRow}>
          <Pressable
            accessibilityRole="button"
            onPress={() => captureOrSelectPhoto(IMAGE_SOURCES.camera)}
            disabled={anyBusy || lockedOut}
            style={({ pressed }) => [styles.sourceButton, styles.sourceDark, (pressed || lockedOut) && { opacity: 0.7 }]}
          >
            <Ionicons name="camera-outline" size={17} color={ui.card} />
            <Text style={[styles.sourceText, styles.sourceTextLight]}>Take photo</Text>
          </Pressable>
          <Pressable
            accessibilityRole="button"
            onPress={() => captureOrSelectPhoto(IMAGE_SOURCES.gallery)}
            disabled={anyBusy || lockedOut}
            style={({ pressed }) => [styles.sourceButton, styles.sourceLight, (pressed || lockedOut) && { opacity: 0.7 }]}
          >
            <Ionicons name="images-outline" size={17} color={ui.ink} />
            <Text style={styles.sourceText}>Library</Text>
          </Pressable>
        </View>
        {picked ? (
          // A photo was chosen but its analysis did not finish: try again.
          <PillButton
            light
            title="Try analyzing again"
            onPress={() => analyze()}
            disabled={!analyzeEnabled({ picked, canAnalyzeFeature: canAnalyze(state.access), busy: anyBusy })}
          />
        ) : null}

        {state.history?.length ? (
          <>
            <Text style={styles.sectionTitle}>Recent</Text>
            <View style={styles.list}>
              {state.history.slice(0, 6).map((item, index) => {
                const status = historyStatusChip(item.status);
                return (
                  <Pressable
                    key={item.analysisId}
                    accessibilityRole="button"
                    accessibilityLabel={`${item.preview || 'Food photo'}, ${item.itemCount} foods, ${status.label}. Open`}
                    onPress={() => openAnalysis(item.analysisId)}
                    style={({ pressed }) => [styles.recentRow, index > 0 && styles.divider, pressed && { opacity: 0.7 }]}
                  >
                    <View style={styles.recentIcon}>
                      <Ionicons name="restaurant-outline" size={16} color={ui.sandInk} />
                    </View>
                    <View style={styles.rowText}>
                      <Text style={styles.rowTitle} numberOfLines={1}>
                        {item.preview || 'Food photo'}
                      </Text>
                      <Text style={styles.rowMeta}>
                        {formatWhen(item.createdAt)} · {item.itemCount} food{item.itemCount === 1 ? '' : 's'}
                      </Text>
                    </View>
                    <Chip label={status.label} tone={status.tone} />
                  </Pressable>
                );
              })}
            </View>
          </>
        ) : null}
      </>
    );
  }

  // Step 2: the estimate — photo, one total, food rows; fix one food at a time.
  function renderEstimate(current) {
    const totals = analysisTotals(current.items);
    const editable = canCorrect(current);
    const confirmState = describeConfirmState(current, confirmBusy, drafts);
    const logged = current.status === 'Confirmed';
    return (
      <>
        <View style={styles.photoWrap}>
          {current.previewUrl ? (
            <Image source={{ uri: current.previewUrl }} style={styles.photo} accessibilityLabel="Analyzed food photo" />
          ) : (
            <View style={[styles.photo, styles.photoEmpty]}>
              <Ionicons name="image-outline" size={36} color={ui.faint} />
            </View>
          )}
          <View style={styles.photoChip}>
            <Chip
              label={logged ? 'In your daily log' : `${current.items.length} food${current.items.length === 1 ? '' : 's'} found`}
              tone={logged ? 'sage' : 'white'}
            />
          </View>
        </View>

        {current.items.length ? (
          <View style={styles.totalTile}>
            <Text style={styles.totalValue}>{totals.calories}</Text>
            <Text style={styles.totalMeta}>
              kcal · P {totals.proteinG} · C {totals.carbsG} · F {totals.fatG}
            </Text>
          </View>
        ) : (
          <Text style={styles.muted}>No food items were detected in that photo. Try another photo.</Text>
        )}

        {current.items.length ? (
          <View style={styles.list}>
            {current.items.map((item, index) =>
              editingIndex === index ? renderEditor(item, index) : (
                <View key={item.itemId} style={[styles.foodRow, index > 0 && styles.divider]}>
                  <View style={styles.rowText}>
                    <Text style={styles.rowTitle}>{item.description}</Text>
                    <Text style={styles.rowMeta}>
                      {formatMacro(item.quantityGrams, 'g')} · {formatMacro(item.estimatedCalories, 'kcal')}
                      {item.isUserCorrected ? ' · edited' : ''}
                    </Text>
                  </View>
                  {editable ? (
                    <Pressable
                      accessibilityRole="button"
                      accessibilityLabel={`Edit ${item.description}`}
                      onPress={() => {
                        setDrafts(draftsFromAnalysis(current));
                        setDraftErrors({});
                        setEditingIndex(index);
                      }}
                      disabled={anyBusy || editingIndex != null}
                      hitSlop={8}
                      style={styles.editHit}
                    >
                      <Ionicons name="pencil-outline" size={17} color={ui.muted} />
                    </Pressable>
                  ) : null}
                </View>
              ),
            )}
          </View>
        ) : null}

        <InfoNote
          title={editable ? 'Estimates · tap the pencil to fix a name or portion' : 'Estimates, not medical measurements'}
          details={[
            'Food names, portions and nutrition are estimated from the photo.',
            ...current.items.map((item) => item.nutritionNote).filter(Boolean),
          ]}
        />

        {logged ? (
          <PillButton title="Take another photo" onPress={startOver} />
        ) : current.items.length ? (
          <>
            {confirmState.hint && editingIndex == null ? <Text style={styles.muted}>{confirmState.hint}</Text> : null}
            <PillButton
              title={confirmState.disabled && editingIndex == null ? confirmState.title : "Add to today's log"}
              onPress={confirm}
              loading={confirmBusy}
              disabled={busy || correctBusy || confirmState.disabled || editingIndex != null}
            />
          </>
        ) : (
          <PillButton title="Take another photo" onPress={startOver} />
        )}
      </>
    );
  }

  // Step 3: edit one food — name, portion with − / + and quick sizes, then Save.
  function renderEditor(item, index) {
    const draft = drafts[index] || { itemId: item.itemId, description: item.description, quantityGrams: '' };
    const presets = portionPresets(item.quantityGrams);
    return (
      <View key={item.itemId} style={[styles.editor, index > 0 && styles.divider]}>
        <Field
          label="Food name"
          value={draft.description}
          onChangeText={(text) => updateDraft(index, { description: text })}
          error={draftErrors[`description-${index}`]}
          editable={!correctBusy}
          autoCapitalize="sentences"
        />
        <Text style={styles.editLabel}>Portion</Text>
        <View style={styles.stepRow}>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="10 grams less"
            onPress={() => updateDraft(index, { quantityGrams: stepGrams(draft.quantityGrams, -10) })}
            disabled={correctBusy}
            style={styles.stepButton}
          >
            <Ionicons name="remove" size={18} color={ui.ink} />
          </Pressable>
          <View style={styles.stepValue}>
            <Text style={styles.stepText}>{draft.quantityGrams || '—'} g</Text>
          </View>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="10 grams more"
            onPress={() => updateDraft(index, { quantityGrams: stepGrams(draft.quantityGrams, 10) })}
            disabled={correctBusy}
            style={styles.stepButton}
          >
            <Ionicons name="add" size={18} color={ui.ink} />
          </Pressable>
        </View>
        {draftErrors[`quantity-${index}`] ? <Text style={styles.errorText}>{draftErrors[`quantity-${index}`]}</Text> : null}
        {presets.length ? (
          <View style={styles.presetRow}>
            {presets.map((size) => {
              const on = String(size.grams) === String(draft.quantityGrams);
              return (
                <Pressable
                  key={size.key}
                  accessibilityRole="button"
                  accessibilityState={{ selected: on }}
                  accessibilityLabel={`${size.label}, ${size.grams} grams`}
                  onPress={() => updateDraft(index, { quantityGrams: String(size.grams) })}
                  disabled={correctBusy}
                  style={[styles.preset, on && styles.presetOn]}
                >
                  <Text style={[styles.presetText, on && styles.presetTextOn]}>{size.label}</Text>
                </Pressable>
              );
            })}
          </View>
        ) : null}
        <View style={styles.editActions}>
          <View style={styles.flex}>
            <PillButton
              title="Save"
              onPress={saveCorrections}
              loading={correctBusy}
              disabled={!canSaveCorrections(state.analysis, drafts, busy || confirmBusy || correctBusy)}
            />
          </View>
          <TextLinks>
            <TextLink title="Cancel" icon={null} onPress={cancelEdit} disabled={correctBusy} />
          </TextLinks>
        </View>
      </View>
    );
  }
}

function formatWhen(iso) {
  if (!iso) return 'Recently';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return 'Recently';
  const today = new Date();
  const yesterday = new Date();
  yesterday.setDate(today.getDate() - 1);
  if (date.toDateString() === today.toDateString()) return 'Today';
  if (date.toDateString() === yesterday.toDateString()) return 'Yesterday';
  return date.toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  flex: { flex: 1 },
  headerTitle: { fontFamily: font.heavy, fontSize: 20, color: ui.ink, letterSpacing: -0.4 },
  headerButton: {
    width: 42,
    height: 42,
    borderRadius: 21,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  muted: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  sectionTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink, marginTop: 4 },

  // Start
  dropZone: {
    alignItems: 'center',
    justifyContent: 'center',
    gap: 8,
    minHeight: 230,
    paddingHorizontal: 24,
    borderRadius: uiRadius.tile,
    borderWidth: 1.5,
    borderStyle: 'dashed',
    borderColor: ui.lineStrong,
    backgroundColor: ui.card,
  },
  dropIcon: {
    width: 60,
    height: 60,
    borderRadius: 30,
    backgroundColor: ui.blush,
    alignItems: 'center',
    justifyContent: 'center',
  },
  dropTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  dropBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  sourceRow: { flexDirection: 'row', gap: 10 },
  sourceButton: {
    flex: 1,
    minHeight: 48,
    borderRadius: uiRadius.pill,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 8,
  },
  sourceDark: { backgroundColor: ui.ink },
  sourceLight: { backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  sourceText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  sourceTextLight: { color: ui.card },

  // Lists
  list: {
    backgroundColor: ui.card,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    overflow: 'hidden',
  },
  divider: { borderTopWidth: 1, borderTopColor: ui.line },
  recentRow: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 10, paddingHorizontal: 12 },
  recentIcon: { width: 32, height: 32, borderRadius: 10, backgroundColor: ui.sand, alignItems: 'center', justifyContent: 'center' },
  rowText: { flex: 1, gap: 1 },
  rowTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowMeta: { fontFamily: font.regular, fontSize: 12, color: ui.muted },

  // Analyzing
  analyzing: { gap: 12 },
  analyzingRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 10, paddingVertical: 8 },
  analyzingText: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },

  // Estimate
  photoWrap: { position: 'relative' },
  photo: { width: '100%', height: 200, borderRadius: uiRadius.tile, backgroundColor: ui.line },
  photoEmpty: { alignItems: 'center', justifyContent: 'center' },
  photoChip: { position: 'absolute', left: 10, bottom: 10 },
  totalTile: {
    flexDirection: 'row',
    alignItems: 'baseline',
    gap: 8,
    backgroundColor: ui.sage,
    borderRadius: uiRadius.row,
    paddingVertical: 10,
    paddingHorizontal: 14,
  },
  totalValue: { fontFamily: font.bold, fontSize: 22, color: ui.ink },
  totalMeta: { fontFamily: font.medium, fontSize: 13, color: ui.sageInk },
  foodRow: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 11, paddingHorizontal: 12 },
  editHit: { width: 34, height: 34, borderRadius: 17, alignItems: 'center', justifyContent: 'center' },

  // Editor
  editor: { padding: 12, gap: 6, backgroundColor: ui.page },
  editLabel: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  stepRow: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  stepButton: {
    width: 42,
    height: 42,
    borderRadius: 21,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  stepValue: {
    flex: 1,
    height: 42,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: ui.lineStrong,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  stepText: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  errorText: { fontFamily: font.regular, fontSize: 12, color: ui.alertInk },
  presetRow: { flexDirection: 'row', gap: 8, marginTop: 4 },
  preset: {
    flex: 1,
    paddingVertical: 8,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.line,
    alignItems: 'center',
  },
  presetOn: { backgroundColor: ui.ink },
  presetText: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  presetTextOn: { color: ui.card },
  editActions: { flexDirection: 'row', alignItems: 'center', gap: 12, marginTop: 6 },
});
