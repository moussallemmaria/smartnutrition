import { StyleSheet, View } from 'react-native';

/**
 * Lightweight vector-style food marks built from Views (no emoji, no photo assets).
 * Transparent composition — each kind is a small illustration for the intro orbit.
 */

export function FoodIllustration({ kind, size = 48 }) {
  switch (kind) {
    case 'strawberry':
      return <Strawberry size={size} />;
    case 'avocado':
      return <Avocado size={size} />;
    case 'orange':
      return <Orange size={size} />;
    case 'broccoli':
      return <Broccoli size={size} />;
    case 'blueberry':
      return <BlueberryCluster size={size} />;
    case 'bread':
      return <Bread size={size} />;
    case 'peach':
      return <Peach size={size} />;
    case 'leaf':
      return <Leaf size={size} />;
    default:
      return <View style={{ width: size, height: size }} />;
  }
}

function Strawberry({ size }) {
  const w = size;
  const h = size;
  return (
    <View style={{ width: w, height: h, alignItems: 'center', justifyContent: 'flex-end' }}>
      <View style={[styles.stem, { width: w * 0.12, height: h * 0.18, marginBottom: -h * 0.04 }]} />
      <View style={{ flexDirection: 'row', gap: 2, marginBottom: -h * 0.06, zIndex: 2 }}>
        <View style={[styles.leafBit, { transform: [{ rotate: '-28deg' }] }]} />
        <View style={[styles.leafBit, { transform: [{ rotate: '28deg' }] }]} />
      </View>
      <View
        style={{
          width: w * 0.78,
          height: h * 0.72,
          borderRadius: w * 0.4,
          backgroundColor: '#E57373',
          alignItems: 'center',
          justifyContent: 'center',
          borderBottomLeftRadius: w * 0.45,
          borderBottomRightRadius: w * 0.45,
        }}
      >
        <View style={[styles.seed, { top: h * 0.16, left: w * 0.18 }]} />
        <View style={[styles.seed, { top: h * 0.28, left: w * 0.42 }]} />
        <View style={[styles.seed, { top: h * 0.4, left: w * 0.22 }]} />
        <View style={[styles.seed, { top: h * 0.34, left: w * 0.52 }]} />
      </View>
    </View>
  );
}

function Avocado({ size }) {
  const w = size;
  const h = size;
  return (
    <View style={{ width: w, height: h, alignItems: 'center', justifyContent: 'center' }}>
      <View
        style={{
          width: w * 0.7,
          height: h * 0.92,
          borderRadius: w * 0.4,
          backgroundColor: '#7CB342',
          alignItems: 'center',
          justifyContent: 'center',
        }}
      >
        <View
          style={{
            width: w * 0.5,
            height: h * 0.7,
            borderRadius: w * 0.3,
            backgroundColor: '#C5E1A5',
            alignItems: 'center',
            justifyContent: 'center',
          }}
        >
          <View
            style={{
              width: w * 0.26,
              height: w * 0.26,
              borderRadius: w * 0.13,
              backgroundColor: '#6D4C41',
            }}
          />
        </View>
      </View>
    </View>
  );
}

function Orange({ size }) {
  const w = size;
  return (
    <View style={{ width: w, height: w, alignItems: 'center', justifyContent: 'center' }}>
      <View
        style={{
          width: w * 0.86,
          height: w * 0.86,
          borderRadius: w * 0.43,
          backgroundColor: '#FFB74D',
          borderWidth: 2,
          borderColor: '#FFA726',
          alignItems: 'center',
          justifyContent: 'center',
          overflow: 'hidden',
        }}
      >
        <View style={{ width: w * 0.55, height: 1.5, backgroundColor: 'rgba(255,255,255,0.45)' }} />
        <View
          style={{
            position: 'absolute',
            width: 1.5,
            height: w * 0.55,
            backgroundColor: 'rgba(255,255,255,0.45)',
          }}
        />
        <View
          style={{
            position: 'absolute',
            width: w * 0.55,
            height: 1.5,
            backgroundColor: 'rgba(255,255,255,0.35)',
            transform: [{ rotate: '45deg' }],
          }}
        />
      </View>
      <View
        style={{
          position: 'absolute',
          top: w * 0.06,
          width: w * 0.16,
          height: w * 0.12,
          borderRadius: 4,
          backgroundColor: '#81C784',
        }}
      />
    </View>
  );
}

function Broccoli({ size }) {
  const w = size;
  const h = size;
  return (
    <View style={{ width: w, height: h, alignItems: 'center', justifyContent: 'flex-end' }}>
      <View style={{ flexDirection: 'row', alignItems: 'flex-end', marginBottom: -h * 0.08, zIndex: 2 }}>
        <View style={[styles.floret, { width: w * 0.38, height: w * 0.38, marginRight: -w * 0.08 }]} />
        <View style={[styles.floret, { width: w * 0.48, height: w * 0.48, zIndex: 1 }]} />
        <View style={[styles.floret, { width: w * 0.36, height: w * 0.36, marginLeft: -w * 0.08 }]} />
      </View>
      <View
        style={{
          width: w * 0.22,
          height: h * 0.34,
          borderRadius: 8,
          backgroundColor: '#AED581',
        }}
      />
    </View>
  );
}

function BlueberryCluster({ size }) {
  const w = size;
  const berry = (left, top, s) => (
    <View
      key={`${left}-${top}`}
      style={{
        position: 'absolute',
        left,
        top,
        width: s,
        height: s,
        borderRadius: s / 2,
        backgroundColor: '#5C6BC0',
        borderWidth: 1,
        borderColor: '#3F51B5',
      }}
    />
  );
  return (
    <View style={{ width: w, height: w }}>
      {berry(w * 0.08, w * 0.28, w * 0.4)}
      {berry(w * 0.42, w * 0.18, w * 0.42)}
      {berry(w * 0.28, w * 0.48, w * 0.4)}
      {berry(w * 0.55, w * 0.5, w * 0.34)}
    </View>
  );
}

function Bread({ size }) {
  const w = size;
  const h = size;
  return (
    <View style={{ width: w, height: h, alignItems: 'center', justifyContent: 'center' }}>
      <View
        style={{
          width: w * 0.9,
          height: h * 0.58,
          borderRadius: w * 0.28,
          backgroundColor: '#FFCC80',
          borderWidth: 2,
          borderColor: '#FFB74D',
          alignItems: 'center',
          justifyContent: 'center',
        }}
      >
        <View
          style={{
            width: w * 0.62,
            height: h * 0.18,
            borderRadius: 8,
            backgroundColor: '#FFE0B2',
          }}
        />
      </View>
    </View>
  );
}

function Peach({ size }) {
  const w = size;
  return (
    <View style={{ width: w, height: w, alignItems: 'center', justifyContent: 'center' }}>
      <View
        style={{
          width: w * 0.78,
          height: w * 0.78,
          borderRadius: w * 0.4,
          backgroundColor: '#FFAB91',
          borderWidth: 2,
          borderColor: '#FF8A65',
        }}
      />
      <View
        style={{
          position: 'absolute',
          top: w * 0.1,
          width: w * 0.2,
          height: w * 0.14,
          borderRadius: 6,
          backgroundColor: '#81C784',
          transform: [{ rotate: '18deg' }],
        }}
      />
    </View>
  );
}

function Leaf({ size }) {
  const w = size;
  return (
    <View style={{ width: w, height: w, alignItems: 'center', justifyContent: 'center' }}>
      <View
        style={{
          width: w * 0.55,
          height: w * 0.82,
          borderRadius: w * 0.4,
          backgroundColor: '#81C784',
          borderTopLeftRadius: w * 0.1,
          borderBottomRightRadius: w * 0.1,
          transform: [{ rotate: '-28deg' }],
          alignItems: 'center',
          justifyContent: 'center',
        }}
      >
        <View style={{ width: 1.5, height: w * 0.5, backgroundColor: 'rgba(255,255,255,0.45)' }} />
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  stem: {
    backgroundColor: '#66BB6A',
    borderRadius: 3,
  },
  leafBit: {
    width: 10,
    height: 8,
    borderRadius: 6,
    backgroundColor: '#66BB6A',
  },
  seed: {
    position: 'absolute',
    width: 3,
    height: 5,
    borderRadius: 2,
    backgroundColor: 'rgba(255,255,255,0.7)',
  },
  floret: {
    borderRadius: 999,
    backgroundColor: '#66BB6A',
  },
});
