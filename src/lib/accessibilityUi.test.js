// NFR-010. Readable contrast, accessible labels, screen-reader controls and text sizing.
// The screens are inspected as source code; this does not replace a check with VoiceOver or TalkBack.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { parse } = require('@babel/parser');
const traverse = require('@babel/traverse').default;
const { UI_PALETTES } = require('./palette');

const SRC = path.join(__dirname, '..');

function screens() {
  const files = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.name.endsWith('.js') && !entry.name.endsWith('.test.js')) files.push(full);
    }
  };
  walk(path.join(SRC, 'app'));
  walk(path.join(SRC, 'components'));
  return files.map((file) => {
    const code = fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n');
    return { name: path.relative(SRC, file).replace(/\\/g, '/'), code };
  });
}

// Calls visit(tag, attributes, path, where) for every JSX element of every screen.
function eachElement(visit) {
  let count = 0;
  for (const { name, code } of screens()) {
    traverse(parse(code, { sourceType: 'unambiguous', plugins: ['jsx'] }), {
      JSXElement(elementPath) {
        const opening = elementPath.node.openingElement;
        const attributes = {};
        for (const item of opening.attributes) {
          if (item.type === 'JSXSpreadAttribute') attributes['...'] = true;
          else attributes[item.name.name] = code.slice(item.start, item.end);
        }
        count += 1;
        visit(opening.name.name, attributes, elementPath, `${name}:${opening.loc.start.line}`);
      },
    });
  }
  assert.ok(count > 1000, 'the screens were read');
}

// WCAG 2 contrast ratio.
function contrast(a, b) {
  const luminance = (hex) => {
    const [r, g, bl] = [1, 3, 5]
      .map((at) => parseInt(hex.slice(at, at + 2), 16) / 255)
      .map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [low, high] = [luminance(a), luminance(b)].sort((x, y) => x - y);
  return (high + 0.05) / (low + 0.05);
}

test('text colors reach the WCAG AA contrast of 4.5 in both palettes', () => {
  assert.equal(Math.round(contrast('#000000', '#FFFFFF')), 21);
  const texts = ['ink', 'inkSoft', 'muted', 'sageInk', 'lavenderInk', 'blushInk', 'sandInk', 'mistInk', 'alertInk'];
  const surfaces = ['page', 'card', 'sage', 'lavender', 'blush', 'sand', 'mist', 'alert'];
  for (const [name, palette] of Object.entries(UI_PALETTES)) {
    for (const text of texts) {
      for (const surface of surfaces) {
        const ratio = contrast(palette[text], palette[surface]);
        assert.ok(ratio >= 4.5, `${name}: ${text} on ${surface} is ${ratio.toFixed(2)}`);
      }
    }
    // The lightest text (hints and placeholders) belongs on white.
    for (const surface of ['page', 'card']) assert.ok(contrast(palette.faint, palette[surface]) >= 4.5, `${name}: faint on ${surface}`);
    // White text on the dark buttons.
    for (const dark of ['ink', 'sageInk']) assert.ok(contrast(palette.card, palette[dark]) >= 4.5, `${name}: white on ${dark}`);
  }
});

test('the light focus green is never used as a text color', () => {
  for (const { name, code } of screens()) {
    assert.doesNotMatch(code, /font(Size|Weight|Family):[^}\n]*[{,\s]color: colors\.focus/, name);
    assert.doesNotMatch(code, /#A29E98/i, name);
  }
});

test('every button has a role and every button without text has a name', () => {
  const problems = [];
  eachElement((tag, attributes, elementPath, where) => {
    // accessible={false}: only hides the keyboard, so it is not announced as a button.
    if (tag !== 'Pressable' || attributes['...'] || /\{false\}/.test(attributes.accessible ?? '')) return;
    if (!attributes.accessibilityRole) problems.push(`${where} no role`);
    if (attributes.accessibilityLabel) return;
    let named = false;
    elementPath.traverse({
      JSXOpeningElement(inner) {
        // Text itself, or a row component that draws its label as text.
        if (/Text$/.test(inner.node.name.name ?? '') || inner.node.attributes.some((item) => ['label', 'title'].includes(item.name?.name))) named = true;
      },
      JSXExpressionContainer(inner) {
        if (inner.node.expression.type === 'Identifier') named = true; // passed-in content
      },
    });
    if (!named) problems.push(`${where} no name`);
  });
  assert.deepEqual(problems, []);
});

test('every text field and switch has a label', () => {
  const problems = [];
  eachElement((tag, attributes, _path, where) => {
    if ((tag === 'TextInput' || tag === 'Switch') && !attributes.accessibilityLabel && !attributes['...']) problems.push(where);
  });
  assert.deepEqual(problems, []);
});

test('no button contains another button or field, which a screen reader could not reach', () => {
  const problems = [];
  eachElement((tag, attributes, elementPath, where) => {
    if (tag !== 'Pressable' || /\{false\}/.test(attributes.accessible ?? '')) return;
    elementPath.traverse({
      JSXOpeningElement(inner) {
        if (inner.node !== elementPath.node.openingElement && /^(Pressable|TextInput|Switch|PillButton|TextLink|PrimaryButton|GhostButton)$/.test(inner.node.name.name ?? '')) {
          problems.push(where);
        }
      },
    });
  });
  assert.deepEqual(problems, []);
});

test('sheets can be closed with a screen reader and by the Android back button', () => {
  const problems = [];
  eachElement((tag, attributes, elementPath, where) => {
    if (tag === 'Modal' && !attributes.onRequestClose) problems.push(`${where} no back action`);
    // The delete-account dialog has its own Cancel button.
    if (attributes.accessibilityViewIsModal && !attributes.onAccessibilityEscape && !attributes.accessibilityRole?.includes('alert')) {
      problems.push(`${where} no escape gesture`);
    }
  });
  assert.deepEqual(problems, []);
});

test('larger phone text is allowed and never cut off without scrolling', () => {
  for (const { name, code } of screens()) {
    // A page without scrolling must hold its own list, or scroll when the text is larger.
    if (/<ScreenShell[^>]*disableContentScroll(?!=)/.test(code)) assert.match(code, /<(ScrollView|FlatList)/, name);
    // A picture header that hides what does not fit must grow with its text.
    assert.doesNotMatch(code, /\{ height: \d{3}, [^}\n]*overflow: 'hidden', justifyContent/, name);
    assert.doesNotMatch(code, /allowFontScaling=\{false\}|allowFontScaling: false|maxFontSizeMultiplier=\{1\}/, name);
  }
});
