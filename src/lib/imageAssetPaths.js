// String paths for documentation and Node tests. Runtime Welcome uses glass + butter yellow (no photo).

const IMAGE_ASSET_PATHS = Object.freeze({
  welcome: Object.freeze({
    // Archived illustration — not rendered on current Welcome.
    illustration: 'assets/images/illustrations/welcome-nutrition-bowl.svg',
  }),
  food: Object.freeze({
    spicyTomatoBurrataRigatoni: 'assets/images/food/spicy-tomato-burrata-rigatoni.jpg',
    harvestVegetableFlatlay: 'assets/images/food/harvest-vegetable-flatlay.jpg',
  }),
  brand: Object.freeze({
    icon: 'assets/images/icon.png',
  }),
  // Archived / not used on Welcome.
  archivedWelcome: Object.freeze({
    floatingSalad: 'assets/images/welcome/floating-salad-bowl.jpg',
    floatingSaladOriginal: 'assets/images/welcome/floating-salad-bowl-original.jpg',
  }),
});

const REFERENCE_ONLY_FOLDERS = Object.freeze(['assets/images/reference']);

/** Photographs and collage concepts that must never be the Welcome visual. */
const FORBIDDEN_WELCOME_HEROES = Object.freeze([
  'assets/images/welcome/floating-salad-bowl.jpg',
  'assets/images/welcome/floating-salad-bowl-original.jpg',
  'assets/images/food/spicy-tomato-burrata-rigatoni.jpg',
  'assets/images/food/harvest-vegetable-flatlay.jpg',
]);

module.exports = {
  IMAGE_ASSET_PATHS,
  REFERENCE_ONLY_FOLDERS,
  FORBIDDEN_WELCOME_HEROES,
};
