// Modern "calm tiles" type: maps a style's fontWeight onto the matching Poppins face
// (each weight is its own font file, so fontWeight itself is dropped to avoid faux bold).

const POPPINS = Object.freeze({
  regular: 'Poppins_400Regular',
  medium: 'Poppins_500Medium',
  semibold: 'Poppins_600SemiBold',
  bold: 'Poppins_700Bold',
  heavy: 'Poppins_800ExtraBold',
});

function poppinsFor(weight) {
  const value = String(weight ?? '400').toLowerCase();
  if (value === 'bold') return POPPINS.bold;
  if (value === 'normal') return POPPINS.regular;
  const number = Number(value);
  if (!Number.isFinite(number) || number < 500) return POPPINS.regular;
  if (number < 600) return POPPINS.medium;
  if (number < 700) return POPPINS.semibold;
  if (number < 800) return POPPINS.bold;
  return POPPINS.heavy;
}

function withPoppinsStyle(style) {
  if (!style || typeof style !== 'object' || Array.isArray(style)) return style;
  if (style.fontFamily) return style;
  const isText = style.fontWeight !== undefined || style.fontSize !== undefined;
  if (!isText) return style;
  const { fontWeight, ...rest } = style;
  return { ...rest, fontFamily: poppinsFor(fontWeight) };
}

// For a StyleSheet.create() input object: every text style gets a Poppins face.
function withPoppins(styles) {
  const out = {};
  for (const [name, style] of Object.entries(styles ?? {})) out[name] = withPoppinsStyle(style);
  return out;
}

module.exports = { POPPINS, poppinsFor, withPoppins, withPoppinsStyle };
