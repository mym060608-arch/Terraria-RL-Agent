using TerrariaRLBridge.Observation;

int passed = 0;
void Test(string name, Action test)
{
	test();
	Console.WriteLine($"PASS {name}");
	passed++;
}
void Check(bool condition)
{
	if (!condition) throw new InvalidOperationException("Assertion failed");
}
var baseline = new PlayerObservationInput(true, 0, 0, 75, 100, false, 1, 1, 120, 240);
void Invalid(PlayerObservationInput input, string reason)
{
	var actual = PlayerObservationMapper.Map(input);
	Check(!actual.Valid && actual.InvalidReason == reason && actual.Fields == default &&
		actual.CenterX == 0 && actual.CenterY == 0);
}

Test("stationary and health ratio", () => {
	var result = PlayerObservationMapper.Map(baseline);
	Check(result.Valid && result.Fields == new PlayerObservation(0, 0, .75f, false, 1, 1));
	Check(result.CenterX == 120 && result.CenterY == 240);
});
Test("left/right and jump/fall retain world units", () => {
	foreach (float x in new[] { -4f, 4f })
	foreach (float y in new[] { -6f, 6f }) {
		var result = PlayerObservationMapper.Map(baseline with { VelocityX = x, VelocityY = y, Facing = (int)MathF.Sign(x) });
		Check(result.Valid && result.Fields.VelocityX == x && result.Fields.VelocityY == y && result.Fields.Facing == MathF.Sign(x));
	}
});
Test("raw speeds beyond model clipping boundary remain raw", () => {
	foreach (float speed in new[] { -float.MaxValue, -32f, 0f, 32f, float.MaxValue }) {
		var result = PlayerObservationMapper.Map(baseline with { VelocityX = speed });
		Check(result.Valid && result.Fields.VelocityX == speed);
	}
});
Test("health zero/full/injury", () => {
	foreach (int life in new[] { 0, 25, 100 })
		Check(PlayerObservationMapper.Map(baseline with { Life = life }).Fields.HealthRatio == life / 100f);
});
Test("death preserves actual velocity and forces health zero", () => {
	var result = PlayerObservationMapper.Map(baseline with { Dead = true, VelocityY = 3 });
	Check(result.Valid && result.Fields.Dead && result.Fields.HealthRatio == 0 && result.Fields.VelocityY == 3);
});
Test("reverse gravity can be recorded", () => {
	var result = PlayerObservationMapper.Map(baseline with { GravityDirection = -1 });
	Check(result.Valid && result.Fields.GravityDirection == -1);
});
Test("missing/inactive player clears whole group", () => Invalid(baseline with { Present = false }, "player_missing_or_inactive"));
Test("bad health range", () => {
	Invalid(baseline with { LifeMax = 0 }, "player_health_out_of_range");
	Invalid(baseline with { LifeMax = -1 }, "player_health_out_of_range");
	Invalid(baseline with { Life = -1 }, "player_health_out_of_range");
	Invalid(baseline with { Life = 101 }, "player_health_out_of_range");
	Invalid(baseline with { Dead = true, Life = -1 }, "player_health_out_of_range");
});
Test("illegal facing/gravity", () => {
	foreach (int facing in new[] { -2, 0, 2 }) Invalid(baseline with { Facing = facing }, "player_facing_out_of_range");
	foreach (float gravity in new[] { 0f, 0.5f, float.NaN, float.PositiveInfinity })
		Invalid(baseline with { GravityDirection = gravity }, "player_gravity_out_of_range");
});
Test("non-finite vectors", () => {
	foreach (float value in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity }) {
		Invalid(baseline with { VelocityX = value }, "player_non_finite");
		Invalid(baseline with { VelocityY = value }, "player_non_finite");
		Invalid(baseline with { CenterX = value }, "player_non_finite");
		Invalid(baseline with { CenterY = value }, "player_non_finite");
	}
});
Test("mapping never writes input", () => {
	var input = baseline;
	var copy = input;
	PlayerObservationMapper.Map(in input);
	Check(input == copy);
});
var good = PlayerObservationMapper.Map(baseline);
Test("world lifecycle and paused sampling", () => {
	var stream = new PlayerObservationStream();
	Check(!stream.Publish(good, 1, true) && stream.Latest == null);
	stream.EnterWorld();
	Check(stream.Publish(good, uint.MaxValue, true));
	var first = stream.Latest.Value;
	Check(first.SampleSequence == 1);
	Check(!stream.Publish(good, 0, false) && stream.Latest == null);
	stream.Publish(good, 0, true);
	Check(stream.Latest.Value.SampleSequence == 2 && stream.Latest.Value.GameTick == 0);
	stream.LeaveWorld();
	Check(stream.Latest == null && !stream.Publish(good, 1, true));
	stream.EnterWorld();
	Check(stream.Latest == null);
	stream.Publish(good, 2, true);
	Check(stream.Latest.Value.WorldSessionId != first.WorldSessionId && stream.Latest.Value.SampleSequence == 1);
});
Test("invalid/read-failed samples replace good sample and recover", () => {
	var stream = new PlayerObservationStream();
	stream.EnterWorld();
	stream.Publish(good, 1, true);
	var old = stream.Latest.Value;
	foreach (var bad in new[] { PlayerObservationMapper.Map(default), PlayerObservationMapper.Invalid("player_read_failed:Test") }) {
		Check(stream.Publish(bad, 2, true));
		Check(stream.Latest.Value.Player == bad && stream.Latest.Value.Player.Fields == default);
	}
	Check(stream.Publish(good, 3, true));
	Check(old.SampleSequence == 1 && old.Player == good && stream.Latest.Value.SampleSequence == 4);
});
Test("debug frequency and reason changes", () => {
	var stream = new PlayerObservationStream();
	stream.EnterWorld();
	for (uint i = 1; i <= 120; i++) Check(stream.Publish(good, i, true) == (i == 1 || i % 60 == 0));
	var bad = PlayerObservationMapper.Invalid("player_read_failed:Test");
	Check(stream.Publish(bad, 121, true));
	Check(!stream.Publish(bad, 122, true));
	Check(stream.Publish(good, 123, true));
});
Console.WriteLine($"Passed {passed} test groups. Synthetic data only; no game runtime acceptance.");
