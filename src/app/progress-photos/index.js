// FR-080 Progress Photos: save, view, compare and delete your own private progress photos.
// No AI analysis and no body measurements; this is personal tracking only. Body-assessment photos are separate.
import Ionicons from '@expo/vector-icons/Ionicons';
import * as ImagePicker from 'expo-image-picker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Image, Platform, Pressable, RefreshControl, ScrollView, StyleSheet, Text, View } from 'react-native';
import { deleteProgressPhoto, listProgressPhotos, uploadProgressPhoto } from '../../api/progressPhotos';
import { PillButton, PillToggle } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import { mapImagePickerResult, resolvePickedAsset } from '../../lib/foodPhotoPick';
import { normalizeNativePickMime } from '../../lib/nativePickMime';
import {
  MESSAGES,
  comparePair,
  formatPhotoDate,
  galleryState,
  pruneSelection,
  selectionHint,
  toggleCompareSelection,
} from '../../lib/progressPhotosUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const MODE_OPTIONS = [
  { value: 'gallery', label: 'Gallery' },
  { value: 'compare', label: 'Compare' },
];

export default function ProgressPhotosScreen() {
  const [photos, setPhotos] = useState([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState(null);
  const [notice, setNotice] = useState(null);
  const [uploading, setUploading] = useState(false);
  const [mode, setMode] = useState('gallery');
  const [selected, setSelected] = useState([]);
  const [viewing, setViewing] = useState(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const busyRef = useRef(false);

  const back = () => (router.canGoBack() ? router.back() : router.replace('/progress'));

  const withSession = useCallback(async () => {
    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/login');
      return null;
    }
    return session;
  }, []);

  const handleUnauthorized = useCallback(async (result) => {
    if (!result?.unauthorized) return false;
    await clearSession();
    router.replace('/login');
    return true;
  }, []);

  const load = useCallback(async ({ soft = false } = {}) => {
    if (soft) setRefreshing(true);
    else setLoading(true);
    const session = await withSession();
    if (!session) return;
    const result = await listProgressPhotos(session.accessToken);
    if (await handleUnauthorized(result)) return;
    if (result.ok) {
      setPhotos(result.photos);
      setSelected((current) => pruneSelection(current, result.photos));
      setViewing((current) => (current ? result.photos.find((photo) => photo.photoId === current.photoId) ?? null : null));
      setError(null);
    } else {
      setError(result.title || MESSAGES.loadFailed);
    }
    setLoading(false);
    setRefreshing(false);
  }, [handleUnauthorized, withSession]);

  useFocusEffect(useCallback(() => { load(); }, [load]));

  const upload = async (picked) => {
    const session = await withSession();
    if (!session) return;
    setUploading(true);
    setNotice(null);
    const result = await uploadProgressPhoto(session.accessToken, picked);
    setUploading(false);
    busyRef.current = false;
    if (await handleUnauthorized(result)) return;
    if (!result.ok) {
      setNotice({ kind: 'warning', title: result.title || MESSAGES.uploadFailed });
      return;
    }
    setNotice({ kind: 'success', title: MESSAGES.saved });
    await load({ soft: true });
  };

  const choosePhoto = async (source) => {
    if (busyRef.current) return;
    busyRef.current = true;
    try {
      const camera = source === 'camera';
      const permission = camera
        ? await ImagePicker.requestCameraPermissionsAsync()
        : await ImagePicker.requestMediaLibraryPermissionsAsync();
      if (!permission.granted) {
        setNotice({ kind: 'warning', title: camera ? 'Allow camera access to take a progress photo. You can enable it in Settings.' : 'Allow photo library access to choose a progress photo. You can enable it in Settings.' });
        busyRef.current = false;
        return;
      }
      const options = { mediaTypes: ['images'], quality: 0.8 };
      const result = camera
        ? await ImagePicker.launchCameraAsync(options)
        : await ImagePicker.launchImageLibraryAsync({
          ...options,
          // iPhone library photos are often HEIC, which the server refuses; Compatible asks iOS for a JPEG.
          preferredAssetRepresentationMode:
            ImagePicker.UIImagePickerPreferredAssetRepresentationMode?.Compatible ?? undefined,
        });
      const mapped = mapImagePickerResult(result, source);
      if (mapped.kind !== 'ready') {
        if (mapped.kind === 'error') setNotice({ kind: 'warning', title: 'The photo could not be opened. Try again.' });
        busyRef.current = false;
        return;
      }
      const resolved = resolvePickedAsset(mapped.asset, { platformOS: Platform.OS, normalizeMime: normalizeNativePickMime });
      if (!resolved.ok) {
        setNotice({ kind: 'warning', title: 'Use a JPEG, PNG or WebP photo.' });
        busyRef.current = false;
        return;
      }
      await upload(resolved.picked);
    } catch {
      busyRef.current = false;
      setUploading(false);
      setNotice({ kind: 'warning', title: 'The photo could not be opened. Try again.' });
    }
  };

  const remove = async () => {
    if (!viewing || deleting) return;
    const session = await withSession();
    if (!session) return;
    setDeleting(true);
    const result = await deleteProgressPhoto(session.accessToken, viewing.photoId);
    setDeleting(false);
    setConfirmDelete(false);
    if (await handleUnauthorized(result)) return;
    if (!result.ok && result.status !== 404) {
      setNotice({ kind: 'warning', title: result.title || MESSAGES.deleteFailed });
      return;
    }
    setNotice({ kind: 'success', title: result.ok ? MESSAGES.deleted : MESSAGES.notFound });
    setViewing(null);
    await load({ soft: true });
  };

  const onPhotoPress = (photo) => {
    if (mode === 'compare') {
      setSelected((current) => toggleCompareSelection(current, photo.photoId));
      return;
    }
    setConfirmDelete(false);
    setViewing(photo);
  };

  const state = galleryState({ loading, error, photos });
  const pair = comparePair(photos, selected);
  const hint = selectionHint(selected);

  if (viewing) {
    return (
      <ScreenShell variant="modern" title="Progress photo" onBack={() => { setViewing(null); setConfirmDelete(false); }}>
        <View style={styles.page}>
          <Text style={styles.kicker}>{formatPhotoDate(viewing.createdAt)}</Text>
          {viewing.url ? (
            <Image source={{ uri: viewing.url }} resizeMethod="resize" style={styles.viewer} resizeMode="contain" accessibilityLabel={`Progress photo from ${formatPhotoDate(viewing.createdAt)}`} />
          ) : (
            <View style={[styles.viewer, styles.placeholder]}><Text style={styles.muted}>{MESSAGES.noPreview}</Text></View>
          )}
          <MessageBox kind={notice?.kind} title={notice?.title} />
          {confirmDelete ? (
            <View style={styles.card}>
              <Text style={styles.cardTitle}>{MESSAGES.deleteTitle}</Text>
              <Text style={styles.muted}>{MESSAGES.deleteBody}</Text>
              <View style={styles.row}>
                <View style={styles.flex}><PillButton title="Cancel" light onPress={() => setConfirmDelete(false)} disabled={deleting} /></View>
                <View style={styles.flex}><PillButton title="Delete" onPress={remove} loading={deleting} /></View>
              </View>
            </View>
          ) : (
            <PillButton title="Delete photo" light onPress={() => setConfirmDelete(true)} />
          )}
        </View>
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" title="Progress photos" onBack={back} disableContentScroll>
      <ScrollView
        contentContainerStyle={styles.page}
        refreshControl={<RefreshControl refreshing={refreshing} onRefresh={() => load({ soft: true })} />}
      >
        <Text style={styles.muted}>Private to you. Saved photos stay until you delete them.</Text>

        <View style={styles.row}>
          <View style={styles.flex}><PillButton title="Take photo" onPress={() => choosePhoto('camera')} disabled={uploading} /></View>
          <View style={styles.flex}><PillButton title="Choose photo" light onPress={() => choosePhoto('gallery')} disabled={uploading} /></View>
        </View>
        {uploading ? (
          <View style={styles.uploading} accessibilityLiveRegion="polite">
            <ActivityIndicator color={ui.ink} />
            <Text style={styles.muted}>Saving your photo…</Text>
          </View>
        ) : null}
        <MessageBox kind={notice?.kind} title={notice?.title} />

        {state === 'loading' ? (
          <View style={styles.center}><ActivityIndicator color={ui.ink} /><Text style={styles.muted}>Loading your photos…</Text></View>
        ) : null}
        {state === 'error' ? (
          <View style={styles.center}>
            <MessageBox kind="warning" title={error} />
            <PillButton title="Try again" onPress={() => load()} />
          </View>
        ) : null}
        {state === 'empty' ? (
          <View style={[styles.card, styles.center]}>
            <Ionicons name="images-outline" size={28} color={ui.muted} />
            <Text style={[styles.muted, styles.centerText]}>{MESSAGES.empty}</Text>
          </View>
        ) : null}

        {state === 'ready' ? (
          <>
            {photos.length >= 2 ? (
              <PillToggle options={MODE_OPTIONS} value={mode} onChange={(value) => { setMode(value); setSelected([]); }} green />
            ) : null}

            {mode === 'compare' ? (
              pair ? (
                <View style={styles.card}>
                  <Text style={styles.cardTitle}>{pair.label}</Text>
                  <View style={styles.row}>
                    {[['Before', pair.before], ['After', pair.after]].map(([label, photo]) => (
                      <View key={label} style={styles.flex}>
                        {photo.url ? (
                          <Image source={{ uri: photo.url }} resizeMethod="resize" style={styles.compareImage} resizeMode="cover" accessibilityLabel={`${label}, ${photo.dateLabel}`} />
                        ) : (
                          <View style={[styles.compareImage, styles.placeholder]}><Text style={styles.muted}>No preview</Text></View>
                        )}
                        <Text style={styles.compareLabel}>{label}</Text>
                        <Text style={styles.muted}>{photo.dateLabel}</Text>
                      </View>
                    ))}
                  </View>
                </View>
              ) : (
                <Text style={styles.muted}>{hint}</Text>
              )
            ) : null}

            <View style={styles.grid}>
              {photos.map((photo) => {
                const isSelected = mode === 'compare' && selected.includes(photo.photoId);
                return (
                  <Pressable
                    key={photo.photoId}
                    onPress={() => onPhotoPress(photo)}
                    accessibilityRole="button"
                    accessibilityState={{ selected: isSelected }}
                    accessibilityLabel={`Progress photo from ${formatPhotoDate(photo.createdAt)}`}
                    style={({ pressed }) => [styles.thumbWrap, isSelected && styles.thumbSelected, pressed && styles.pressed]}
                  >
                    {photo.url ? (
                      <Image source={{ uri: photo.url }} resizeMethod="resize" style={styles.thumb} resizeMode="cover" />
                    ) : (
                      <View style={[styles.thumb, styles.placeholder]}><Ionicons name="image-outline" size={20} color={ui.muted} /></View>
                    )}
                    <Text style={styles.thumbDate} numberOfLines={1}>{formatPhotoDate(photo.createdAt)}</Text>
                    {isSelected ? <View style={styles.check}><Ionicons name="checkmark" size={14} color={ui.card} /></View> : null}
                  </Pressable>
                );
              })}
            </View>
          </>
        ) : null}
      </ScrollView>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  page: { gap: 12, paddingBottom: 24 },
  row: { flexDirection: 'row', gap: 10 },
  flex: { flex: 1 },
  kicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  center: { paddingVertical: 32, alignItems: 'center', gap: 10 },
  centerText: { textAlign: 'center' },
  uploading: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  card: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 10 },
  cardTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  thumbWrap: { width: '31%', borderRadius: 16, borderWidth: 2, borderColor: 'transparent', overflow: 'hidden', backgroundColor: ui.card },
  thumbSelected: { borderColor: ui.sageInk },
  thumb: { width: '100%', aspectRatio: 3 / 4, backgroundColor: ui.line },
  thumbDate: { fontFamily: font.regular, fontSize: 11, color: ui.inkSoft, paddingHorizontal: 6, paddingVertical: 4 },
  check: { position: 'absolute', top: 6, right: 6, width: 22, height: 22, borderRadius: 11, backgroundColor: ui.sageInk, alignItems: 'center', justifyContent: 'center' },
  placeholder: { alignItems: 'center', justifyContent: 'center', backgroundColor: ui.line },
  viewer: { width: '100%', aspectRatio: 3 / 4, borderRadius: 22, backgroundColor: ui.line },
  compareImage: { width: '100%', aspectRatio: 3 / 4, borderRadius: 16, backgroundColor: ui.line },
  compareLabel: { fontFamily: font.semibold, fontSize: 13, color: ui.ink, marginTop: 6 },
  pressed: { opacity: 0.8 },
});
