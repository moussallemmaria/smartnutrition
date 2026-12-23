using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9E System Administrator restaurant dishes (in-memory; no database connection). The database-side rules
/// (RetiredAt set by the trigger, no deletion, no new offers of retired dishes) are in Scripts/ApplyCatalogRetirement.sql
/// and covered by CatalogRetirementSchemaTests.
/// </summary>
public sealed class AdminDishCatalogTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 21, 9, 30, 0, DateTimeKind.Utc);

    private static AdminDishCreateRequest Create(
        Guid? restaurantId,
        string? name = "Chicken shawarma",
        decimal? calories = 650m,
        decimal? price = 8.50m,
        string? currency = "USD",
        IReadOnlyList<Guid>? allergens = null,
        bool omitAllergens = false) =>
        new()
        {
            RestaurantId = restaurantId,
            Name = name,
            EstimatedCalories = calories,
            ProteinG = 40m,
            CarbsG = 55m,
            FatG = 28.5m,
            Price = price,
            Currency = currency,
            AllergenIds = omitAllergens ? null : allergens ?? [],
        };

    private static AdminDishRequest Edit(
        string? name = "Chicken shawarma plate",
        decimal? calories = 700m,
        decimal? price = 9.00m,
        string? currency = "USD",
        IReadOnlyList<Guid>? allergens = null) =>
        new() { Name = name, EstimatedCalories = calories, Price = price, Currency = currency, AllergenIds = allergens };

    [Fact]
    public async Task Admin_creates_an_active_dish_under_an_active_restaurant_with_one_audit_entry_in_one_commit()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Shawarma Spot");

        var result = await world.Service().CreateAsync(world.Admin, Create(restaurant, "  Falafel   wrap ", allergens: [world.Sesame]), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var dish = result.Value!;
        Assert.Equal("Falafel   wrap", dish.Name);
        Assert.Equal(restaurant, dish.RestaurantId);
        Assert.Equal("Shawarma Spot", dish.RestaurantName);
        Assert.Equal(DomainRules.CatalogStatuses.Active, dish.RestaurantCatalogStatus);
        Assert.Equal(DomainRules.CatalogStatuses.Active, dish.CatalogStatus);
        Assert.Null(dish.RetiredAt);
        Assert.Equal(8.50m, dish.Price);
        Assert.Equal("USD", dish.Currency);
        Assert.Equal(Now, dish.LastUpdatedAt);
        Assert.Equal(["Sesame"], dish.Allergens.Select(a => a.Name));
        Assert.Equal(1, world.Commits);

        await using var db = world.Context();
        Assert.Equal([world.Sesame], await db.DishAllergens.Where(l => l.DishID == dish.DishId).Select(l => l.AllergenID).ToListAsync());
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(AdminDishCatalogService.Actions.Create, entry.Action);
        Assert.Equal(DomainRules.AdminAudit.RestaurantDish, entry.ResourceType);
        Assert.Equal(dish.DishId.ToString("D"), entry.ResourceID);
        Assert.Equal(world.AdminId, entry.ActorUserID);
        Assert.Null(entry.BeforeValues);
        var after = JsonNode.Parse(entry.AfterValues!)!;
        Assert.Equal(restaurant.ToString("D"), (string?)after["RestaurantID"]);
        Assert.Equal("Falafel   wrap", (string?)after["Name"]);
        Assert.Equal(world.Sesame.ToString("D"), (string?)after["AllergenIds"]![0]);
        Assert.Equal(1, world.SavesWithDishAndAudit);
        Assert.Equal(0, world.SavesWithDishOnly);
    }

    [Theory]
    [InlineData("", 1, "1", "USD", "name")]
    [InlineData("   ", 1, "1", "USD", "name")]
    [InlineData("Bad\u0007name", 1, "1", "USD", "name")]
    [InlineData("Soup", -1, "1", "USD", "estimatedCalories")]
    [InlineData("Soup", 1000000, "1", "USD", "estimatedCalories")]
    [InlineData("Soup", 100.123, "1", "USD", "estimatedCalories")]
    [InlineData("Soup", 100, "-1", "USD", "price")]
    [InlineData("Soup", 100, "1.001", "USD", "price")]
    [InlineData("Soup", 100, "100000000", "USD", "price")]
    [InlineData("Soup", 100, "5", null, "currency")]
    [InlineData("Soup", 100, null, "USD", "currency")]
    [InlineData("Soup", 100, "5", "usd", "currency")]
    [InlineData("Soup", 100, "5", "US", "currency")]
    [InlineData("Soup", 100, "5", "US1", "currency")]
    public async Task Invalid_values_are_refused_with_the_field_and_nothing_is_saved(
        string name, double calories, string? price, string? currency, string field)
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Soup Kitchen");

        var result = await world.Service().CreateAsync(world.Admin, Create(restaurant, name, (decimal)calories, price is null ? null : decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), currency), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Contains(field, result.Errors!.Keys);
        await world.AssertNothingSavedAsync(seededDishes: 0);
    }

    [Fact]
    public async Task Only_schema_rules_apply_with_optional_values_and_no_unique_names()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Grill House");
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Invalid, (await service.CreateAsync(world.Admin, Create(restaurant, new string('a', 161)), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Create(restaurant, new string('a', 160)), default)).Outcome);
        var bare = new AdminDishCreateRequest { RestaurantId = restaurant, Name = "Bread", AllergenIds = [] };
        var stored = (await service.CreateAsync(world.Admin, bare, default)).Value!;
        Assert.Null(stored.EstimatedCalories);
        Assert.Null(stored.Price);
        Assert.Null(stored.Currency);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Create(restaurant, "bread", calories: 999999.99m, price: 99999999.99m), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Create(restaurant, "Water", price: 0m, currency: " LBP "), default)).Outcome);
        await using var db = world.Context();
        Assert.Equal(4, await db.RestaurantDishes.CountAsync());
        Assert.Equal("LBP", (await db.RestaurantDishes.SingleAsync(d => d.Name == "Water")).Currency);
    }

    [Fact]
    public async Task Creation_requires_a_known_active_restaurant_and_declared_known_allergens()
    {
        var world = await World.CreateAsync();
        var active = await world.AddRestaurantAsync("Open Place");
        var retired = await world.AddRestaurantAsync("Closed Place", DomainRules.CatalogStatuses.Retired);
        var service = world.Service();

        var missing = await service.CreateAsync(world.Admin, Create(null), default);
        Assert.Equal(ClinicManagementOutcome.Invalid, missing.Outcome);
        Assert.Contains("restaurantId", missing.Errors!.Keys);
        Assert.Contains("restaurantId", (await service.CreateAsync(world.Admin, Create(Guid.Empty), default)).Errors!.Keys);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.CreateAsync(world.Admin, Create(Guid.NewGuid()), default)).Outcome);
        var underRetired = await service.CreateAsync(world.Admin, Create(retired), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, underRetired.Outcome);
        Assert.Equal(AdminDishCatalogService.Messages.RestaurantRetired, underRetired.Message);

        Assert.Contains("allergenIds", (await service.CreateAsync(world.Admin, Create(active, omitAllergens: true), default)).Errors!.Keys);
        Assert.Contains("allergenIds", (await service.CreateAsync(world.Admin, Create(active, allergens: [Guid.NewGuid()]), default)).Errors!.Keys);
        Assert.Contains("allergenIds", (await service.CreateAsync(world.Admin, Create(active, allergens: [Guid.Empty]), default)).Errors!.Keys);
        var many = Enumerable.Range(0, AdminDishCatalogService.MaxAllergens + 1).Select(_ => Guid.NewGuid()).ToList();
        Assert.Contains("allergenIds", (await service.CreateAsync(world.Admin, Create(active, allergens: many), default)).Errors!.Keys);

        await world.AssertNothingSavedAsync(seededDishes: 0);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended)]
    public async Task Only_an_active_system_admin_can_list_or_change_dishes(string role, string status)
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Falafel House");
        var dish = await world.AddDishAsync(restaurant, "Falafel");
        var caller = AdminActor.ForTests(await world.AddUserAsync("Caller", role, status));
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(caller.UserId, null, null, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, Create(restaurant), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, Create(null, ""), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, dish, Edit(), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RetireAsync(caller, dish, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ReactivateAsync(caller, dish, default)).Outcome);
        await world.AssertNothingSavedAsync(seededDishes: 1);
        await using var db = world.Context();
        Assert.Equal(DomainRules.CatalogStatuses.Active, (await db.RestaurantDishes.SingleAsync()).CatalogStatus);
    }

    [Fact]
    public async Task Edit_updates_values_keeps_the_restaurant_replaces_allergens_only_when_sent_and_audits_before_and_after()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Tahini Bar");
        var dish = (await world.Service().CreateAsync(world.Admin, Create(restaurant, "Hummus", allergens: [world.Sesame]), default)).Value!;
        world.Clock.Advance(TimeSpan.FromHours(2));

        var kept = await world.Service().UpdateAsync(world.Admin, dish.DishId, Edit(" Hummus ", calories: 720m, price: null, currency: null), default);
        Assert.Equal(ClinicManagementOutcome.Ok, kept.Outcome);
        Assert.Equal("Hummus", kept.Value!.Name);
        Assert.Equal(720m, kept.Value.EstimatedCalories);
        Assert.Equal(restaurant, kept.Value.RestaurantId);
        Assert.Null(kept.Value.Price);
        Assert.Null(kept.Value.Currency);
        Assert.Equal(Now.AddHours(2), kept.Value.LastUpdatedAt);
        Assert.Equal(["Sesame"], kept.Value.Allergens.Select(a => a.Name));

        var replaced = await world.Service().UpdateAsync(world.Admin, dish.DishId, Edit("Hummus", allergens: [world.Peanut]), default);
        Assert.Equal(["Peanuts"], replaced.Value!.Allergens.Select(a => a.Name));

        await using var db = world.Context();
        Assert.Equal(1, await db.RestaurantDishes.CountAsync());
        Assert.Equal(restaurant, (await db.RestaurantDishes.SingleAsync()).RestaurantID);
        var updates = await db.AdminAuditLog.Where(e => e.Action == AdminDishCatalogService.Actions.Update).ToListAsync();
        Assert.Equal(2, updates.Count);
        var withAllergenChange = updates.Single(e => e.AfterValues!.Contains(world.Peanut.ToString("D"), StringComparison.Ordinal));
        Assert.Contains(world.Sesame.ToString("D"), withAllergenChange.BeforeValues!, StringComparison.Ordinal);
        Assert.Contains("\"Name\":\"Hummus\"", withAllergenChange.BeforeValues!, StringComparison.Ordinal);
        Assert.Contains("\"EstimatedCalories\":720", withAllergenChange.BeforeValues!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retired_dishes_and_dishes_of_retired_restaurants_cannot_be_edited()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Corner Cafe");
        var retiredDish = await world.AddDishAsync(restaurant, "Old special", DomainRules.CatalogStatuses.Retired);
        var closed = await world.AddRestaurantAsync("Closed Cafe", DomainRules.CatalogStatuses.Retired);
        var dishOfClosed = await world.AddDishAsync(closed, "Croissant");
        var service = world.Service();

        var retiredEdit = await service.UpdateAsync(world.Admin, retiredDish, Edit(), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, retiredEdit.Outcome);
        Assert.Equal(AdminDishCatalogService.Messages.RetiredEdit, retiredEdit.Message);
        var closedEdit = await service.UpdateAsync(world.Admin, dishOfClosed, Edit(), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, closedEdit.Outcome);
        Assert.Equal(AdminDishCatalogService.Messages.RestaurantRetired, closedEdit.Message);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.UpdateAsync(world.Admin, Guid.NewGuid(), Edit(), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.UpdateAsync(world.Admin, Guid.Empty, Edit(), default)).Outcome);

        await world.AssertNothingSavedAsync(seededDishes: 2);
        await using var db = world.Context();
        Assert.All(await db.RestaurantDishes.ToListAsync(), d => Assert.Equal(Base, d.LastUpdatedAt));
    }

    [Fact]
    public async Task Retiring_keeps_the_dish_and_its_allergens_only_the_status_is_sent_and_it_stops_being_offered()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Seafood Shack");
        var dish = await world.AddDishAsync(restaurant, "Shrimp plate", allergens: [world.Shellfish]);

        var retired = await world.Service().RetireAsync(world.Admin, dish, default);

        Assert.Equal(ClinicManagementOutcome.Ok, retired.Outcome);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, retired.Value!.CatalogStatus);
        // RetiredAt comes from the database trigger only; the in-memory provider has none, so the service never sets it.
        Assert.Null(retired.Value.RetiredAt);
        Assert.Equal(Base, retired.Value.LastUpdatedAt);
        Assert.Equal(["Shellfish"], retired.Value.Allergens.Select(a => a.Name));

        await using var db = world.Context();
        var stored = await db.RestaurantDishes.SingleAsync();
        Assert.Equal(DomainRules.CatalogStatuses.Retired, stored.CatalogStatus);
        Assert.Equal("Shrimp plate", stored.Name);
        Assert.Equal(restaurant, stored.RestaurantID);
        Assert.Single(await db.DishAllergens.ToListAsync());
        Assert.Empty(await CatalogAvailability.OfferableDishes(db).ToListAsync());
        var entry = await db.AdminAuditLog.SingleAsync(e => e.Action == AdminDishCatalogService.Actions.Retire);
        Assert.Equal("{\"CatalogStatus\":\"Active\"}", entry.BeforeValues);
        Assert.Equal("{\"CatalogStatus\":\"Retired\"}", entry.AfterValues);
    }

    [Fact]
    public async Task Reactivation_is_refused_while_the_restaurant_is_retired_and_repeats_are_refused()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Bakery");
        var dish = await world.AddDishAsync(restaurant, "Manousheh");
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.ReactivateAsync(world.Admin, dish, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, dish, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.RetireAsync(world.Admin, dish, default)).Outcome);

        await world.SetRestaurantStatusAsync(restaurant, DomainRules.CatalogStatuses.Retired);
        var blocked = await service.ReactivateAsync(world.Admin, dish, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, blocked.Outcome);
        Assert.Equal(AdminDishCatalogService.Messages.RestaurantRetired, blocked.Message);
        await using (var db = world.Context())
        {
            Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.RestaurantDishes.SingleAsync()).CatalogStatus);
        }

        // An active dish of a retired restaurant can still be retired.
        var other = await world.AddDishAsync(restaurant, "Zaatar bread");
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, other, default)).Outcome);

        await world.SetRestaurantStatusAsync(restaurant, DomainRules.CatalogStatuses.Active);
        var reactivated = await service.ReactivateAsync(world.Admin, dish, default);
        Assert.Equal(DomainRules.CatalogStatuses.Active, reactivated.Value!.CatalogStatus);
        Assert.Null(reactivated.Value.RetiredAt);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RetireAsync(world.Admin, Guid.NewGuid(), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ReactivateAsync(world.Admin, Guid.Empty, default)).Outcome);

        await using var check = world.Context();
        Assert.Equal(
            new[] { AdminDishCatalogService.Actions.Reactivate, AdminDishCatalogService.Actions.Retire, AdminDishCatalogService.Actions.Retire }.Order(StringComparer.Ordinal),
            (await check.AdminAuditLog.Select(e => e.Action).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Hummus bowl")]
    [InlineData("hummus")]
    [InlineData("Hummus  ")]
    public async Task Renaming_a_dish_is_refused_with_409_and_nothing_changes(string requested)
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Tahini Bar");
        var dish = await world.AddDishAsync(restaurant, "Hummus", allergens: [world.Sesame]);

        var result = await world.Service().UpdateAsync(world.Admin, dish, Edit(requested, calories: 900m, allergens: [world.Peanut]), default);

        if (requested.Trim() == "Hummus")
        {
            // Surrounding spaces are trimmed as on create, so this is the same name and the edit succeeds.
            Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
            Assert.Equal("Hummus", result.Value!.Name);
            return;
        }

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(AdminDishCatalogService.Messages.RenameBlocked, result.Message);
        Assert.Equal(0, world.Commits);
        await using var db = world.Context();
        var stored = await db.RestaurantDishes.SingleAsync();
        Assert.Equal("Hummus", stored.Name);
        Assert.Equal(400m, stored.EstimatedCalories);
        Assert.Equal(Base, stored.LastUpdatedAt);
        Assert.Equal([world.Sesame], await db.DishAllergens.Select(l => l.AllergenID).ToListAsync());
        Assert.Equal(0, await db.AdminAuditLog.CountAsync());
    }

    [Fact]
    public async Task Every_other_supported_value_of_an_active_dish_stays_editable()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Grill House");
        var dish = await world.AddDishAsync(restaurant, "Mixed grill", allergens: [world.Sesame]);

        var request = new AdminDishRequest
        {
            Name = "Mixed grill",
            EstimatedCalories = 950.5m,
            ProteinG = 70m,
            CarbsG = 20.25m,
            FatG = 60m,
            Price = 14.75m,
            Currency = "EUR",
            AllergenIds = [world.Peanut, world.Shellfish],
        };
        var result = await world.Service().UpdateAsync(world.Admin, dish, request, default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var edited = result.Value!;
        Assert.Equal((950.5m, 70m, 20.25m, 60m, 14.75m, "EUR"), (edited.EstimatedCalories!.Value, edited.ProteinG!.Value, edited.CarbsG!.Value, edited.FatG!.Value, edited.Price!.Value, edited.Currency!));
        Assert.Equal(["Peanuts", "Shellfish"], edited.Allergens.Select(a => a.Name));
        Assert.Equal(Now, edited.LastUpdatedAt);
        Assert.Equal(restaurant, edited.RestaurantId);
        Assert.Equal("Mixed grill", edited.Name);
    }

    [Fact]
    public async Task Creation_and_reactivation_work_under_an_active_restaurant()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Open Kitchen");
        var service = world.Service();

        var created = await service.CreateAsync(world.Admin, Create(restaurant, "Lentil soup"), default);
        Assert.Equal(ClinicManagementOutcome.Ok, created.Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, created.Value!.DishId, default)).Outcome);
        var reactivated = await service.ReactivateAsync(world.Admin, created.Value.DishId, default);
        Assert.Equal(ClinicManagementOutcome.Ok, reactivated.Outcome);
        Assert.Equal(DomainRules.CatalogStatuses.Active, reactivated.Value!.CatalogStatus);

        await using var db = world.Context();
        Assert.Equal([created.Value.DishId], await CatalogAvailability.OfferableDishes(db).Select(d => d.DishID).ToListAsync());
    }

    [Fact]
    public async Task A_database_refusal_because_the_restaurant_was_retired_meanwhile_answers_409_and_keeps_nothing()
    {
        // The service checks the restaurant under FOR SHARE; protect_catalog_dish_restaurant (Scripts/ApplyCatalogRetirement.sql)
        // enforces the same rule for every login and raises catalog_restaurant_is_retired. That refusal is a 409, not a 503.
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Racing Diner");
        var dish = await world.AddDishAsync(restaurant, "Burger", DomainRules.CatalogStatuses.Retired);
        world.FailAudit = () => throw new DbUpdateException("refused", new PostgresException("catalog_restaurant_is_retired", "ERROR", "ERROR", "P0001"));
        var service = world.Service();

        var create = await service.CreateAsync(world.Admin, Create(restaurant, "Fries"), default);
        var reactivate = await service.ReactivateAsync(world.Admin, dish, default);

        Assert.Equal((ClinicManagementOutcome.Conflict, AdminDishCatalogService.Messages.RestaurantRetired), (create.Outcome, create.Message));
        Assert.Equal((ClinicManagementOutcome.Conflict, AdminDishCatalogService.Messages.RestaurantRetired), (reactivate.Outcome, reactivate.Message));
        var status = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Reactivate(dish, default));
        Assert.Equal(StatusCodes.Status409Conflict, status.StatusCode);
        Assert.Equal(0, world.Commits);
        await using var db = world.Context();
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.RestaurantDishes.SingleAsync()).CatalogStatus);
        Assert.Equal(0, await db.AdminAuditLog.CountAsync());
    }

    public static TheoryData<Func<Exception>> AuditFailures => new()
    {
        () => new DbUpdateException("refused", new PostgresException("admin_audit_log_requires_system_administrator", "ERROR", "ERROR", "P0001")),
        () => new NpgsqlException("down"),
    };

    [Theory]
    [MemberData(nameof(AuditFailures))]
    public async Task When_the_audit_entry_cannot_be_saved_nothing_is_kept(Func<Exception> failure)
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Kebab Place");
        var dish = await world.AddDishAsync(restaurant, "Kebab", allergens: [world.Sesame]);
        world.FailAudit = () => throw failure();
        var service = world.Service();

        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Create(restaurant, "New", allergens: [world.Peanut]), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, dish, Edit("Kebab", allergens: [world.Peanut]), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, dish, default)).Outcome);

        Assert.Equal(0, world.Commits);
        await using var db = world.Context();
        var stored = await db.RestaurantDishes.SingleAsync();
        Assert.Equal("Kebab", stored.Name);
        Assert.Equal(DomainRules.CatalogStatuses.Active, stored.CatalogStatus);
        Assert.Equal([world.Sesame], await db.DishAllergens.Select(l => l.AllergenID).ToListAsync());
        Assert.Equal(0, await db.AdminAuditLog.CountAsync());
    }

    [Fact]
    public async Task List_searches_filters_by_restaurant_and_status_pages_in_name_order_and_shows_the_restaurant()
    {
        var world = await World.CreateAsync();
        var grill = await world.AddRestaurantAsync("Grill");
        var cafe = await world.AddRestaurantAsync("Cafe", DomainRules.CatalogStatuses.Retired);
        await world.AddDishAsync(grill, "Apple salad");
        await world.AddDishAsync(grill, "Apricot tart");
        await world.AddDishAsync(grill, "Banana split", DomainRules.CatalogStatuses.Retired);
        await world.AddDishAsync(cafe, "Pineapple juice", allergens: [world.Peanut]);
        var service = world.Service();

        var apples = (await service.ListAsync(world.AdminId, " APPLE ", null, null, null, null, default)).Value!;
        Assert.Equal(["Apple salad", "Pineapple juice"], apples.Items.Select(i => i.Name));
        var juice = apples.Items[1];
        Assert.Equal("Cafe", juice.RestaurantName);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, juice.RestaurantCatalogStatus);
        Assert.Equal(DomainRules.CatalogStatuses.Active, juice.CatalogStatus);
        Assert.Equal(["Peanuts"], juice.Allergens.Select(a => a.Name));

        Assert.Equal(["Pineapple juice"], (await service.ListAsync(world.AdminId, null, cafe, null, null, null, default)).Value!.Items.Select(i => i.Name));
        var retired = (await service.ListAsync(world.AdminId, null, grill, "retired", null, null, default)).Value!.Items.Single();
        Assert.Equal("Banana split", retired.Name);
        Assert.Equal(Base, retired.RetiredAt);
        Assert.Empty((await service.ListAsync(world.AdminId, null, Guid.NewGuid(), null, null, null, default)).Value!.Items);
        var page = (await service.ListAsync(world.AdminId, null, null, "Active", 2, 2, default)).Value!;
        Assert.Equal(["Pineapple juice"], page.Items.Select(i => i.Name));
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);

        foreach (var (search, restaurant, status, number, size, field) in new (string?, Guid?, string?, int?, int?, string)[]
        {
            (new string('a', 101), null, null, null, null, "search"), ("a\u0001", null, null, null, null, "search"),
            (null, Guid.Empty, null, null, null, "restaurantId"), (null, null, "Deleted", null, null, "status"),
            (null, null, null, 0, null, "page"), (null, null, null, null, 101, "pageSize"),
        })
        {
            var invalid = await service.ListAsync(world.AdminId, search, restaurant, status, number, size, default);
            Assert.Equal(ClinicManagementOutcome.Invalid, invalid.Outcome);
            Assert.Contains(field, invalid.Errors!.Keys);
        }
    }

    [Fact]
    public async Task Endpoints_answer_201_200_400_401_403_404_and_409_and_trust_only_the_stored_role()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Tabbouleh Hub");
        var closed = await world.AddRestaurantAsync("Closed Hub", DomainRules.CatalogStatuses.Retired);
        var clinicAdmin = await world.AddUserAsync("Manager", DomainRules.Roles.ClinicAdmin);
        AdminDishesController Admin() => world.Controller(Principal(world.AdminId));

        var created = Assert.IsType<ObjectResult>(await Admin().Create(Create(restaurant, "Tabbouleh"), default));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var dish = Assert.IsType<AdminDishSummary>(created.Value);

        var invalid = Assert.IsAssignableFrom<ObjectResult>(await Admin().Create(Create(restaurant, ""), default));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
        Assert.IsType<ValidationProblemDetails>(invalid.Value);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<ObjectResult>(await Admin().Create(Create(Guid.NewGuid()), default)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await Admin().Create(Create(closed), default)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await Admin().Reactivate(dish.DishId, default)).StatusCode);

        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await Admin().Retire(dish.DishId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await Admin().Update(dish.DishId, Edit(), default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await Admin().Reactivate(dish.DishId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await Admin().Update(dish.DishId, Edit("Tabbouleh"), default)).StatusCode);
        var rename = Assert.IsAssignableFrom<ObjectResult>(await Admin().Update(dish.DishId, Edit("Tabbouleh large"), default));
        Assert.Equal(StatusCodes.Status409Conflict, rename.StatusCode);
        Assert.Equal(AdminDishCatalogService.Messages.RenameBlocked, Assert.IsAssignableFrom<ProblemDetails>(rename.Value).Title);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await Admin().List("tabbouleh", restaurant, null, null, null, default)).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<ObjectResult>(await Admin().Retire(Guid.NewGuid(), default)).StatusCode);

        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        var spoofed = world.Controller(Principal(clinicAdmin, claimedRole: DomainRules.Roles.Admin));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.Retire(dish.DishId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.List(null, null, null, null, null, default)).StatusCode);

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Retire(dish.DishId, default));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).Create(Create(restaurant, "Forged"), default));
    }

    [Fact]
    public void Requests_refuse_client_supplied_status_timestamps_actor_identity_or_a_restaurant_change()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var extras = new[]
        {
            "\"catalogStatus\":\"Active\"", "\"retiredAt\":null", "\"lastUpdatedAt\":\"2026-01-01T00:00:00Z\"",
            "\"actorUserId\":\"" + Guid.NewGuid() + "\"", "\"role\":\"Admin\"", "\"dishId\":\"" + Guid.NewGuid() + "\"",
            "\"externalDishKey\":\"menu:1\"",
        };
        foreach (var extra in extras)
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminDishCreateRequest>("{\"name\":\"Soup\"," + extra + "}", options));
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminDishRequest>("{\"name\":\"Soup\"," + extra + "}", options));
        }

        // An edit can never move a dish to another restaurant.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminDishRequest>("{\"name\":\"Soup\",\"restaurantId\":\"" + Guid.NewGuid() + "\"}", options));
        Assert.DoesNotContain(typeof(AdminDishRequest).GetProperties(), p => p.Name == "RestaurantId");
        Assert.Equal(
            ["RestaurantId", "Name", "EstimatedCalories", "ProteinG", "CarbsG", "FatG", "Price", "Currency", "AllergenIds"],
            typeof(AdminDishCreateRequest).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Controller_has_no_delete_endpoint_and_is_registered()
    {
        var methods = typeof(AdminDishesController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(methods, m => m.GetCustomAttributes<HttpDeleteAttribute>().Any());
        Assert.Equal("api/admin/dishes", typeof(AdminDishesController).GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.NotNull(typeof(AdminDishesController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
        Assert.Equal("{dishId:guid}/retire", typeof(AdminDishesController).GetMethod(nameof(AdminDishesController.Retire))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Equal("{dishId:guid}/reactivate", typeof(AdminDishesController).GetMethod(nameof(AdminDishesController.Reactivate))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Equal("{dishId:guid}", typeof(AdminDishesController).GetMethod(nameof(AdminDishesController.Update))!.GetCustomAttribute<HttpPutAttribute>()!.Template);
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminDishCatalogService>();", File.ReadAllText(Find("Program.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Service_never_deletes_dishes_never_moves_them_never_sets_retirement_time_and_locks_dish_and_restaurant()
    {
        var code = File.ReadAllText(Find(Path.Combine("Admin", "AdminDishCatalogService.cs")));

        Assert.DoesNotMatch(new Regex(@"RestaurantDishes\.(Remove|RemoveRange)|Restaurants\.(Remove|Update|Attach)|ExecuteDelete|ExecuteUpdate|DELETE\s+FROM"), code);
        Assert.DoesNotMatch(new Regex(@"\.RetiredAt\s*=(?!=)"), code);
        // RestaurantID is assigned once, in the new dish's initializer; an existing dish's restaurant is never assigned.
        Assert.DoesNotMatch(new Regex(@"\.RestaurantID\s*=(?!=)"), code);
        Assert.Single(Regex.Matches(code, @"RestaurantID = restaurant\.RestaurantID,"));
        Assert.Contains("FOR UPDATE", code, StringComparison.Ordinal);
        Assert.Contains("FOR SHARE", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("IsActiveAdminAsync(db, actor.UserId", StringComparison.Ordinal) < code.IndexOf("FOR UPDATE\")", StringComparison.Ordinal));
        foreach (var action in new[] { AdminDishCatalogService.Actions.Create, AdminDishCatalogService.Actions.Update, AdminDishCatalogService.Actions.Retire, AdminDishCatalogService.Actions.Reactivate })
        {
            Assert.Matches(DomainRules.AdminAudit.ActionPattern, action);
        }
    }

    private static string Find(string relative)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }

    private static ClaimsPrincipal Principal(Guid userId, string? claimedRole = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (claimedRole is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, claimedRole));
            claims.Add(new Claim("app_role", claimedRole));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, SupabaseAccessTokenValidator.AuthenticationType));
    }

    private sealed class SimpleProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }

    private sealed class ManualClock(DateTime start) : TimeProvider
    {
        private DateTimeOffset _now = new(start);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }

    /// <summary>Counts saves and throws when an audit entry is being saved, if asked to (the database refusing it).</summary>
    private sealed class SaveObserver(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var dish = tracker.Entries<RestaurantDish>().Any(entry => entry.State is EntityState.Added or EntityState.Modified);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (dish && audit) world.SavesWithDishAndAudit++;
            else if (dish) world.SavesWithDishOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-dish-catalog-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public AdminActor Admin => AdminActor.ForTests(AdminId);
        public Guid Peanut { get; } = Guid.NewGuid();
        public Guid Sesame { get; } = Guid.NewGuid();
        public Guid Shellfish { get; } = Guid.NewGuid();
        public ManualClock Clock { get; } = new(Now);
        public Action? FailAudit { get; set; }
        public int SavesWithDishAndAudit { get; set; }
        public int SavesWithDishOnly { get; set; }
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", DomainRules.Roles.Admin, id: world.AdminId);
            await using var db = world.Context();
            db.Allergens.AddRange(
                new Allergen { AllergenID = world.Peanut, Name = "Peanuts" },
                new Allergen { AllergenID = world.Sesame, Name = "Sesame" },
                new Allergen { AllergenID = world.Shellfish, Name = "Shellfish" });
            await db.SaveChangesAsync();
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).AddInterceptors(new SaveObserver(this)).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context(), _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));

        public AdminDishCatalogService Service() => new(this, new AdminAuditService(this, TimeProvider.System), Clock);

        public AdminDishesController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminDishesController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string name, string role, string status = DomainRules.AccountStatuses.Active, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = name, Email = $"{userId:N}@fr077.test", Role = role, CreatedAt = Base, AccountStatus = status });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task<Guid> AddRestaurantAsync(string name, string status = DomainRules.CatalogStatuses.Active)
        {
            var restaurantId = Guid.NewGuid();
            await using var db = Context();
            db.Restaurants.Add(new Restaurant
            {
                RestaurantID = restaurantId,
                Name = name,
                CatalogStatus = status,
                RetiredAt = status == DomainRules.CatalogStatuses.Retired ? Base : null,
            });
            await db.SaveChangesAsync();
            return restaurantId;
        }

        public async Task SetRestaurantStatusAsync(Guid restaurantId, string status)
        {
            await using var db = Context();
            var restaurant = await db.Restaurants.SingleAsync(r => r.RestaurantID == restaurantId);
            restaurant.CatalogStatus = status;
            restaurant.RetiredAt = status == DomainRules.CatalogStatuses.Retired ? Base : null;
            await db.SaveChangesAsync();
        }

        public async Task<Guid> AddDishAsync(Guid restaurantId, string name, string status = DomainRules.CatalogStatuses.Active, IReadOnlyList<Guid>? allergens = null)
        {
            var dishId = Guid.NewGuid();
            await using var db = Context();
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = dishId,
                RestaurantID = restaurantId,
                Name = name,
                EstimatedCalories = 400m,
                LastUpdatedAt = Base,
                CatalogStatus = status,
                RetiredAt = status == DomainRules.CatalogStatuses.Retired ? Base : null,
            });
            foreach (var allergen in allergens ?? [])
            {
                db.DishAllergens.Add(new DishAllergen { DishID = dishId, AllergenID = allergen });
            }

            await db.SaveChangesAsync();
            SavesWithDishOnly = 0;
            return dishId;
        }

        public async Task AssertNothingSavedAsync(int seededDishes)
        {
            await using var db = Context();
            Assert.Equal(seededDishes, await db.RestaurantDishes.CountAsync());
            Assert.Equal(0, await db.DishAllergens.CountAsync());
            Assert.Equal(0, await db.AdminAuditLog.CountAsync());
        }
    }
}
