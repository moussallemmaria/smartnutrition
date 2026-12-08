import * as ImagePicker from 'expo-image-picker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import {
  ActionSheetIOS,
  ActivityIndicator,
  Alert,
  Image,
  Platform,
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
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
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
  correctionDraftsAreDirty,
  describeAccess,
  describeConfirmState,
  draftsFromAnalysis,
  formatMacro,
  subscriptionPrompt,
  validateCorrectionDrafts,
} from '../../lib/foodPhotoUi';
import { normalizeNativePickMime } from '../../lib/nativePickMime';
import { describeUri } from '../../lib/uploadErrorDiag';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';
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

  const analyze = async () => {
    diagAnalyze('button pressed', {
      status: state.status,
      busy,
      hasPicked: Boolean(picked),
      canAnalyze: canAnalyze(state.access),
      platform: Platform.OS,
      picked: picked
        ? {
            ...describeUri(picked.uri),
            mimeType: picked.mimeType || null,
            namePresent: Boolean(picked.name),
            hasWebFile: Boolean(picked.webFile),
          }
        : null,
    });
    if (state.status !== 'ready' || busy || !picked) {
      diagAnalyze('early return before upload', {
        reason:
          state.status !== 'ready' ? 'not-ready' : busy ? 'busy' : !picked ? 'no-photo' : 'unknown',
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
    const result = await analyzeFoodPhoto(state.session.accessToken, picked);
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
      setNotice(result);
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
    setNotice({ kind: 'success', title: 'Corrections saved. Review nutrition, then confirm into your daily log.' });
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
      title: 'Added to your daily food log. Estimates are not medical measurements.',
    });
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

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" title="Food photo analysis" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Food photo analysis" onBack={back}>
        <MessageBox {...state.message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  const prompt = subscriptionPrompt(state.access);

  return (
    <ScreenShell variant="modern" title="Food photo analysis" onBack={back}>
      <Text style={styles.lede}>
        Photograph a meal to estimate foods and nutrition. Review the estimate, then confirm to add it to your
        daily food log. Analyzing alone does not change your tracking.
      </Text>
      <Text style={styles.access}>{describeAccess(state.access)}</Text>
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
      {prompt ? (
        <MessageBox kind="warning" title={prompt.title} errors={prompt.body ? [prompt.body] : []} />
      ) : null}
      {notice ? (
        <MessageBox
          kind={notice.kind}
          title={notice.title}
          errors={notice.errors || (notice.body ? [notice.body] : [])}
        />
      ) : null}

      {picked ? <Image source={{ uri: picked.uri }} style={styles.preview} accessibilityLabel="Selected food photo" /> : null}

      <PrimaryButton
        title={choosePhotoButtonTitle(Boolean(picked))}
        onPress={pickPhoto}
        showArrow={false}
        disabled={busy || confirmBusy || correctBusy}
      />
      <PrimaryButton
        title={busy ? 'Analyzing…' : 'Analyze photo'}
        onPress={analyze}
        disabled={
          !analyzeEnabled({
            picked,
            canAnalyzeFeature: canAnalyze(state.access),
            busy: busy || confirmBusy || correctBusy,
          })
        }
        showArrow={false}
      />

      {state.analysis ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Latest analysis</Text>
          <Text style={styles.meta}>Status: {state.analysis.status}</Text>
          {state.analysis.foodLogId ? (
            <Text style={styles.meta}>In daily log · food log linked</Text>
          ) : null}
          {state.analysis.previewUrl ? (
            <Image
              source={{ uri: state.analysis.previewUrl }}
              style={styles.preview}
              accessibilityLabel="Analyzed food photo"
            />
          ) : null}
          {state.analysis.items.length === 0 ? (
            <Text style={styles.empty}>No food items were detected in that photo.</Text>
          ) : canCorrect(state.analysis) ? (
            (() => {
              const draftsDirty = correctionDraftsAreDirty(state.analysis, drafts);
              return (
            <>
              <Text style={styles.empty}>
                Correct food names and portions before confirming. Nutrition updates when you save.
              </Text>
              {state.analysis.items.map((item, index) => {
                const draft = drafts[index] || {
                  itemId: item.itemId,
                  description: item.description,
                  quantityGrams: item.quantityGrams == null ? '' : String(item.quantityGrams),
                };
                return (
                  <View key={item.itemId} style={styles.item}>
                    <Field
                      label={`Food ${index + 1}`}
                      value={draft.description}
                      onChangeText={(text) => updateDraft(index, { description: text })}
                      error={draftErrors[`description-${index}`]}
                      editable={!busy && !confirmBusy && !correctBusy}
                      autoCapitalize="sentences"
                    />
                    <Field
                      label="Portion (grams)"
                      value={draft.quantityGrams}
                      onChangeText={(text) => updateDraft(index, { quantityGrams: text })}
                      error={draftErrors[`quantity-${index}`]}
                      editable={!busy && !confirmBusy && !correctBusy}
                      keyboardType="decimal-pad"
                    />
                    <Text style={styles.itemMeta}>
                      {draftsDirty ? 'Last saved nutrition · ' : ''}
                      {formatMacro(item.estimatedCalories, 'kcal')} · P {formatMacro(item.proteinG, 'g')} · C{' '}
                      {formatMacro(item.carbsG, 'g')} · F {formatMacro(item.fatG, 'g')}
                      {item.isUserCorrected ? ' · Corrected' : ''}
                    </Text>
                    {item.nutritionNote ? <Text style={styles.empty}>{item.nutritionNote}</Text> : null}
                  </View>
                );
              })}
              <PrimaryButton
                title={correctBusy ? 'Saving corrections…' : 'Save corrections'}
                onPress={saveCorrections}
                disabled={
                  !canSaveCorrections(state.analysis, drafts, busy || confirmBusy || correctBusy)
                }
                showArrow={false}
              />
            </>
              );
            })()
          ) : (
            state.analysis.items.map((item) => (
              <View key={item.itemId} style={styles.item}>
                <Text style={styles.itemTitle}>{item.description}</Text>
                <Text style={styles.itemMeta}>
                  {formatMacro(item.quantityGrams, 'g')} · {formatMacro(item.estimatedCalories, 'kcal')} · P{' '}
                  {formatMacro(item.proteinG, 'g')} · C {formatMacro(item.carbsG, 'g')} · F{' '}
                  {formatMacro(item.fatG, 'g')}
                </Text>
              </View>
            ))
          )}
          {(() => {
            const confirmState = describeConfirmState(state.analysis, confirmBusy, drafts);
            return (
              <>
                {confirmState.hint ? <Text style={styles.empty}>{confirmState.hint}</Text> : null}
                <PrimaryButton
                  title={confirmState.title}
                  onPress={confirm}
                  disabled={busy || correctBusy || confirmState.disabled}
                  showArrow={false}
                />
              </>
            );
          })()}
        </View>
      ) : null}

      {state.history?.length ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Recent analyses</Text>
          {state.history.slice(0, 8).map((item) => (
            <Text key={item.analysisId} style={styles.historyRow}>
              {(item.preview || 'Food photo')} · {item.itemCount} item{item.itemCount === 1 ? '' : 's'} · {item.status}
            </Text>
          ))}
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = calmSheet({
  center: { paddingVertical: 80, alignItems: 'center' },
  lede: { color: colors.muted, fontSize: 15, lineHeight: 22 },
  access: { color: colors.buttonText, fontSize: 14, fontWeight: '600' },
  preview: {
    width: '100%',
    height: 220,
    borderRadius: radius.card,
    backgroundColor: colors.blue,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 10,
  },
  cardTitle: { fontSize: 17, fontWeight: '800', color: colors.text },
  meta: { color: colors.muted, fontSize: 13 },
  empty: { color: colors.muted },
  item: { gap: 2 },
  itemTitle: { fontSize: 15, fontWeight: '700', color: colors.text },
  itemMeta: { fontSize: 13, color: colors.muted },
  historyRow: { fontSize: 13, color: colors.text },
});
