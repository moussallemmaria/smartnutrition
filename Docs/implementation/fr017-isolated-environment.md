# FR-017 — Isolated database verification

Use only the empty testing Supabase project **`oyfkgluxjnflnppkjyb`**.

Never apply migrations, triggers, or destructive SQL to the shared project **`punnhqbwgvprdjrvtwpf`**.

## Setup (local, gitignored)

```powershell
Copy-Item appsettings.Fr017Isolated.example.json appsettings.Fr017Isolated.json
```

Edit `appsettings.Fr017Isolated.json` and set `ConnectionStrings:DefaultConnection` to the **isolated** database password for `oyfkgluxjnflnppkjyb` only.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Fr017Isolated"
dotnet run --no-build -c Release -- fr017-isolated-setup
```

(Or build first, then run.) The command:

1. Refuses any connection whose project ref is not `oyfkgluxjnflnppkjyb`
2. Applies EF migrations through `DatabaseMigrationRunner.TargetMigration` (`20261114105432_AddMealCatalogSeed`)
3. Ensures role `smartnutrition_api` exists
4. Applies `Scripts/ApplyMealSwapQuotaTrigger.sql`
5. Verifies trigger/function privileges and a concurrent free-swap probe

`Deletion:PermanentProcessingEnabled` stays false. Do not enable FR-004 permanent deletion here.

## What this does not do

- It does not modify the shared production project.
- It does not create Auth users or Storage buckets unless you add them separately.
- Full `ProposedSupabaseAuthRlsAndStorage.sql` remains a separate, approved step.
