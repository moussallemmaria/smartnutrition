// Central image mapping for Expo. Only paths that exist in assets/images are listed.
// Reference UI screenshots are intentionally omitted so they cannot be shown as product content.
// Welcome uses a vector illustration component + SVG path — not food photography.

const images = Object.freeze({
  food: Object.freeze({
    spicyTomatoBurrataRigatoni: require('../../assets/images/food/spicy-tomato-burrata-rigatoni.jpg'),
    harvestVegetableFlatlay: require('../../assets/images/food/harvest-vegetable-flatlay.jpg'),
  }),
  brand: Object.freeze({
    icon: require('../../assets/images/icon.png'),
  }),
});

/** Welcome uses Butter Yellow + glass — no photograph mapping. */
function welcomeHero() {
  return null;
}

/** @deprecated Food photography is not used on Welcome. */
function welcomeBackground() {
  return null;
}

function foodImage(key) {
  return images.food[key] ?? null;
}

module.exports = {
  images,
  welcomeHero,
  welcomeBackground,
  foodImage,
};
