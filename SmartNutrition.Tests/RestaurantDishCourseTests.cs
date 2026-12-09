using SmartNutrition.Restaurants;
using Xunit;
using Course = SmartNutrition.Restaurants.RestaurantDishCourse.Course;

namespace SmartNutrition.Tests;

// FR-034: each meal of the plan is only offered restaurant dishes of the matching kind,
// ranked against that meal's own share of the day.
public class RestaurantDishCourseTests
{
    [Theory]
    [InlineData("L'AMI JEAN RICE PUDDING", Course.Dessert)]
    [InlineData("GLUTEN FREE CHOCOLATE CAKE", Course.Dessert)]
    [InlineData("NAMOURA", Course.Dessert)]
    [InlineData("BOOZA GHAZEL EL BANET", Course.Dessert)]
    [InlineData("ICE CREAM & SORBET (4 PCS)", Course.Dessert)]
    [InlineData("HOMEMADE LEMONADE", Course.Drink)]
    [InlineData("SAN PELLEGRINO", Course.Drink)]
    [InlineData("LEBANESE COFFEE", Course.Drink)]
    [InlineData("ALMAZA", Course.Drink)]
    [InlineData("Garlic paste", Course.Condiment)]
    [InlineData("علبة ثوم كبيرة", Course.Condiment)]
    [InlineData("Salad Small", Course.Side)]
    [InlineData("Potato Box", Course.Side)]
    [InlineData("CHICH TAOUK", Course.Main)]
    [InlineData("Chicken Burger", Course.Main)]
    [InlineData("Pancakes with honey", Course.Main)]
    [InlineData("Fish And Rice", Course.Main)]
    public void Menu_dishes_are_sorted_into_courses(string name, Course expected) =>
        Assert.Equal(expected, RestaurantDishCourse.Classify(name, null, null));

    [Fact]
    public void A_dessert_described_as_one_in_arabic_is_a_dessert() =>
        Assert.Equal(Course.Dessert, RestaurantDishCourse.Classify("KARABIJ", null, "حلوى سميد محشوة بالفستق"));

    [Theory]
    [InlineData("ALMAZA", true)]
    [InlineData("HEINEKEN", true)]
    [InlineData("NON-ALCOHOLIC BEER", false)]
    [InlineData("HOMEMADE ICED TEA", false)]
    [InlineData("Koussa Warak Inab and Cutlets", false)]
    [InlineData("علبة سلطة روسية كبيرة", false)]
    public void Alcoholic_drinks_are_recognised(string name, bool alcoholic) =>
        Assert.Equal(alcoholic, RestaurantDishCourse.IsAlcoholic(name, null));

    [Theory]
    [InlineData(Course.Main, "Lunch", true)]
    [InlineData(Course.Side, "Dinner", true)]
    [InlineData(Course.Dessert, "Lunch", false)]
    [InlineData(Course.Drink, "Breakfast", false)]
    [InlineData(Course.Condiment, "Dinner", false)]
    [InlineData(Course.Dessert, "Snack", true)]
    [InlineData(Course.Main, "Snack", false)]
    [InlineData(Course.Drink, "Drink", true)]
    [InlineData(Course.Dessert, "Drink", false)]
    public void Each_meal_type_gets_its_own_kind_of_dish(Course course, string slotType, bool fits) =>
        Assert.Equal(fits, RestaurantDishCourse.FitsSlot(course, slotType));

    [Fact]
    public void Each_meal_gets_the_plan_share_of_the_day_not_an_even_split()
    {
        string[] day = ["Breakfast", "Lunch", "Dinner", "Snack", "Drink"];
        Assert.Equal(0.35m, RestaurantRecommendationService.SlotShare("Lunch", day));
        Assert.Equal(0.10m, RestaurantRecommendationService.SlotShare("Snack", day));
        Assert.Equal(0m, RestaurantRecommendationService.SlotShare("Drink", day));
        Assert.Equal(0.30m, RestaurantRecommendationService.SlotShare("Breakfast", ["Breakfast", "Lunch", "Dinner", "Drink"]));
    }

    [Theory]
    [InlineData("Zaatar manousheh", null, "Breakfast", true)]
    [InlineData("Beef Burger and Eggs", null, "Breakfast", true)]
    [InlineData("فتة باذنجان بالحبق", "FATTIT BETENJAN BEL HABAK", "Breakfast", true)]
    [InlineData("Chicken Burger", null, "Breakfast", false)]
    [InlineData("Lamb and Rice", null, "Breakfast", false)]
    [InlineData("Eggplant moussaka", null, "Breakfast", false)]
    [InlineData("Zaatar manousheh", null, "Lunch", false)]
    [InlineData("Lamb and Rice", null, "Lunch", true)]
    [InlineData("طبق اليوم", "PLAT DU JOUR", "Lunch", true)]
    [InlineData("Chicken Burger", null, "Lunch", true)]
    [InlineData("Lamb and Rice", null, "Dinner", false)]
    [InlineData("Fasolya, Molokhia, and Bamia", null, "Dinner", false)]
    [InlineData("Chicken Burger", null, "Dinner", true)]
    [InlineData("CHICH TAOUK", null, "Dinner", true)]
    [InlineData("Beef Burger and Eggs", null, "Dinner", true)]
    [InlineData("Zaatar manousheh", null, "Dinner", false)]
    [InlineData("NAMOURA", null, "Snack", true)]
    [InlineData("L'AMI JEAN RICE PUDDING", null, "Lunch", false)]
    [InlineData("كفتة", "KAFTA", "Breakfast", false)]
    [InlineData("كفتة", "KAFTA", "Dinner", true)]
    [InlineData("Russian Salad Large", "علبة سلطة روسية كبيرة", "Lunch", true)]
    [InlineData("Kibbeh and Shishbarak", "Kibbeh Sheshberek", "Lunch", true)]
    [InlineData("Stuffed Zucchini, Grape Leaves, and Cutlets", "Koussa Warak Inab and Cutlets", "Dinner", false)]
    public void Breakfast_lunch_and_dinner_each_get_dishes_eaten_at_that_time(string name, string? displayName, string slotType, bool fits) =>
        Assert.Equal(fits, RestaurantDishCourse.FitsMeal(name, displayName, null, slotType));
}
