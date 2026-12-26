-- NFR-011 load test: synthetic data for a THROWAWAY LOCAL database only. Never run it on a Supabase project.
\set ON_ERROR_STOP on
DO $$ BEGIN
  IF current_database() <> 'nfr002_disposable' OR host(inet_server_addr()) <> '127.0.0.1' THEN RAISE EXCEPTION 'throwaway local database only'; END IF;
END $$;
SET session_replication_role = replica;
CREATE FUNCTION pg_temp.k(t text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT md5(t)::uuid $$;
-- 1..users: regular users (the last 200 have no meal plan yet); dietitians; clinics.
INSERT INTO "Users"("UserID","FullName","Email","Role","CreatedAt") SELECT pg_temp.k('u'||i),'Load User '||i,'u'||i||'@example.test','User',now()-interval '60 days' FROM generate_series(1,:users) i;
INSERT INTO "Users"("UserID","FullName","Email","Role","CreatedAt") SELECT pg_temp.k('d'||i),'Load Dietitian '||i,'d'||i||'@example.test','Dietitian',now()-interval '90 days' FROM generate_series(1,50) i;
INSERT INTO "Users"("UserID","FullName","Email","Role","CreatedAt") SELECT pg_temp.k('c'||i),'Load Manager '||i,'c'||i||'@example.test','ClinicAdmin',now()-interval '90 days' FROM generate_series(1,10) i;
INSERT INTO "Clinics"("ClinicID","ClinicName","ManagerUserID") SELECT pg_temp.k('clinic'||i),'Load Clinic '||i,pg_temp.k('c'||i) FROM generate_series(1,10) i;
INSERT INTO "Dietitians"("DietitianID","Specialization","VerificationStatus","ConsultationPrice","ConsultationCurrency","ClinicID","OffersOnline","OffersInPerson")
  SELECT pg_temp.k('d'||i),'Weight management','Verified',40,'USD',pg_temp.k('clinic'||(i%10+1)),true,true FROM generate_series(1,50) i;
INSERT INTO "UserProfiles"("UserID","DateOfBirth","Gender","HeightCm","WeightKg","ActivityLevel","WorkoutType","Goal","PreferredMealsPerDay","TimeZone")
  SELECT pg_temp.k('u'||i),'1995-04-01',CASE i%2 WHEN 0 THEN 'Male' ELSE 'Female' END,165+i%20,65+i%25,'ModeratelyActive','Mixed','LoseWeight',3,'Asia/Beirut' FROM generate_series(1,:users) i;
INSERT INTO "NutritionAssessments"("AssessmentID","UserID","AssessedAt","EstimatedBMI","EstimatedBMR","EstimatedTDEE","CalorieTarget","ProteinTargetG","CarbTargetG","FatTargetG","WaterTargetMl","NutritionalDirection")
  SELECT pg_temp.k('a'||i),pg_temp.k('u'||i),now()-interval '20 days',25,1500,2200,1800,110,190,60,2300,'Deficit' FROM generate_series(1,:users) i;
-- Two weeks of finished plans and one current week.
INSERT INTO "MealPlans"("PlanID","UserID","AssessmentID","StartDate","EndDate","Status","AdaptationLevel")
  SELECT pg_temp.k('p'||i||'-'||w),pg_temp.k('u'||i),pg_temp.k('a'||i),current_date-2-7*w,current_date+4-7*w,CASE w WHEN 0 THEN 'Active' ELSE 'Completed' END,'Basic'
  FROM generate_series(1,:users-200) i, generate_series(0,2) w;
INSERT INTO "PlanDays"("PlanDayID","PlanID","PlanDate","IsFlexibleDay","WaterTargetMl") SELECT gen_random_uuid(),"PlanID","StartDate"+d,false,2000 FROM "MealPlans", generate_series(0,6) d;
INSERT INTO "ScheduledWaterIntakes"("ScheduledWaterID","PlanDayID","SortOrder","Status") SELECT gen_random_uuid(),"PlanDayID",o,'Planned' FROM "PlanDays", generate_series(1,8) o;
INSERT INTO "MealSlots"("SlotID","PlanDayID","SlotType","PreparationMode","Status") SELECT gen_random_uuid(),"PlanDayID",t,'Home','Planned' FROM "PlanDays", unnest(ARRAY['Breakfast','Lunch','Dinner']) t;
CREATE TEMP TABLE m AS SELECT "MealID", row_number() OVER (ORDER BY "MealID") - 1 AS n, count(*) OVER () AS total FROM "Meals";
INSERT INTO "MealOptions"("SlotID","MealID","OptionRank") SELECT s."SlotID", m."MealID", r FROM "MealSlots" s CROSS JOIN generate_series(1,3) r JOIN m ON m.n = (abs(hashtext(s."SlotID"::text)::bigint) + r*17) % m.total;
UPDATE "MealSlots" s SET "SelectedMealID"=o."MealID","Status"='Completed' FROM "MealOptions" o, "PlanDays" d WHERE o."SlotID"=s."SlotID" AND o."OptionRank"=1 AND d."PlanDayID"=s."PlanDayID" AND d."PlanDate"<current_date;
INSERT INTO "FoodLogs"("FoodLogID","UserID","MealID","MealSlotID","ConsumedAt","QuantityGrams","EstimatedCalories","ProteinG","CarbsG","FatG","Source","ConfirmedByUser")
  SELECT gen_random_uuid(),p."UserID",s."SelectedMealID",s."SlotID",d."PlanDate"+time '12:00',350,550,30,60,18,'Plan',true FROM "MealSlots" s JOIN "PlanDays" d USING("PlanDayID") JOIN "MealPlans" p USING("PlanID") WHERE s."Status"='Completed';
INSERT INTO "WaterLogs"("WaterLogID","UserID","ConsumedAt","AmountMl") SELECT gen_random_uuid(),pg_temp.k('u'||i),now()-d*interval '1 day'-n*interval '1 hour',250 FROM generate_series(1,:users) i, generate_series(1,20) d, generate_series(1,5) n;
INSERT INTO "ActivityLogs"("ActivityID","UserID","ActivityDate","ActivityType","Source","DurationMinutes") SELECT gen_random_uuid(),pg_temp.k('u'||i),current_date-d*2,'Cardio','Manual',30 FROM generate_series(1,:users) i, generate_series(1,12) d;
INSERT INTO "ProgressRecords"("ProgressID","UserID","RecordedOn","WeightKg") SELECT gen_random_uuid(),pg_temp.k('u'||i),current_date-d*5,75-d*0.2 FROM generate_series(1,:users) i, generate_series(1,8) d;
INSERT INTO "ClientAssignments"("DietitianID","UserID","AssignedAt","Status") SELECT pg_temp.k('d'||(i%50+1)),pg_temp.k('u'||i),now()-interval '15 days','Active' FROM generate_series(1,:users/2) i;
INSERT INTO "Appointments"("AppointmentID","UserID","DietitianID","StartsAt","EndsAt","Mode","Status","ConsultationPriceSnapshot","ConsultationCurrency","CreatedAt","ClinicID","ClinicAttribution")
  SELECT gen_random_uuid(),pg_temp.k('u'||i),pg_temp.k('d'||(i%50+1)),date_trunc('hour',now())+(n*30-40)*interval '1 day'+(i/50)*interval '1 hour',date_trunc('hour',now())+(n*30-40)*interval '1 day'+(i/50+1)*interval '1 hour','Online',CASE WHEN n=2 THEN 'Booked' ELSE 'Completed' END,40,'USD',now()-interval '45 days',pg_temp.k('clinic'||((i%50+1)%10+1)),'Booking'
  FROM generate_series(1,:users) i, generate_series(1,2) n;
INSERT INTO "DietitianAvailability"("AvailabilityID","DietitianID","StartsAt","EndsAt","Mode","Status") SELECT gen_random_uuid(),pg_temp.k('d'||i),date_trunc('hour',now())+interval '40 days'+h*interval '1 hour',date_trunc('hour',now())+interval '40 days'+(h+1)*interval '1 hour','Online','Open' FROM generate_series(1,50) i, generate_series(1,40) h;
RESET session_replication_role;
ANALYZE;
