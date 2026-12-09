import { dishPhotoSlug, mealPhotoKey, otherMealPhotoKey } from '../lib/mealPhotos';
import DISH_PHOTOS from './dishPhotoMap';
import RESTAURANT_DISH_PHOTOS from './restaurantDishPhotoMap';

// Bundled meal-type photos. Metro needs literal require() paths.
const PHOTOS = {
  breakfast: require('../../assets/images/meals/breakfast.jpg'),
  lunch: require('../../assets/images/meals/lunch.jpg'),
  dinner: require('../../assets/images/meals/dinner.jpg'),
  snack: require('../../assets/images/meals/snack.jpg'),
  drink: require('../../assets/images/meals/drink.jpg'),
};

// Image source for a meal type, or null when there is no photo (show the icon).
export function mealPhotoFor(slotType) {
  const key = mealPhotoKey(slotType);
  return key ? PHOTOS[key] : null;
}

// A different photo from the one mealPhotoFor(slotType) returns, for a second spot on the same screen.
export function otherMealPhotoFor(slotType) {
  return PHOTOS[otherMealPhotoKey(slotType)];
}

// Photo of the dish itself when the meal is in the catalog, otherwise the meal-type photo (or null).
export function dishPhotoFor(mealName, slotType) {
  return (mealName && DISH_PHOTOS[dishPhotoSlug(mealName)]) || mealPhotoFor(slotType);
}

// Photo of a restaurant dish (by its English name or display name), or null to show the plain tile.
export function restaurantDishPhotoFor(dish) {
  if (!dish) return null;
  for (const name of [dish.dishName, dish.displayName, dish.name]) {
    const photo = name ? RESTAURANT_DISH_PHOTOS[dishPhotoSlug(name)] : null;
    if (photo) return photo;
  }
  return null;
}
