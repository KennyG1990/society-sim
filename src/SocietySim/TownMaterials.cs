namespace Brickward.CombinedLoad;

public sealed record MixReview(int ReviewerId, int Tick, int Predicted, int Measured, bool Agreed);
public sealed record MixTrial(int AuthorId, int Tick, int StiffPieces, int AtOne, int AtTwo, MixReview? Review);

public sealed partial class CitySimulation
{
    // A fictional beam of eight reusable pieces. Stiff pieces resist bending; the remaining
    // flexible pieces keep joints aligned up to a load threshold. Deflection is in game marks.
    private int MeasureBeam(int stiff, int load)
    {
        if (Physics is {} laws) return laws.SupportTravelMm(stiff, load);
        // Retain the earlier bench and readings in towns founded under older rules.
        int alignedLoad = (9 - stiff) / 2;
        int slip = Math.Max(0, load - alignedLoad) * Math.Max(0, stiff - 2);
        return load * (10 - stiff) + slip;
    }

    private void UseMaterialsBench(int i, int ward)
    {
        TryJigAtBench(i, ward);
        var trials = Needs!.Wards[ward].MaterialTrials;
        int day = tick / DayMinutes;
        int start = DailyDraw(i, day, 457) * trials.Length / 100;
        // An open claim from somebody else takes priority over another original trial.
        for (int step = 0; step < trials.Length; step++)
        {
            int mix = (start + step) % trials.Length;
            if (trials[mix] is not { Review: null } trial || trial.AuthorId == i + 1 || trial.Tick >= tick) continue;
            int prediction = trial.AtTwo + (trial.AtTwo - trial.AtOne);
            int observation = MeasureBeam(mix, 3);
            var review = new MixReview(i + 1, tick, prediction, observation, observation == prediction);
            trials[mix] = trial with { Review = review };
            NeedReceipt(i, ward, review.Agreed ? "material_replicated" : "material_disputed",
                $"I retested resident {trial.AuthorId}'s {mix}/8 mix at load three. Its linear prediction was {prediction} marks; I measured {observation}.");
            return;
        }
        for (int step = 0; step < trials.Length; step++)
        {
            int mix = (start + step) % trials.Length;
            if (trials[mix] != null) continue;
            int one = MeasureBeam(mix, 1), two = MeasureBeam(mix, 2);
            trials[mix] = new(i + 1, tick, mix, one, two, null);
            NeedReceipt(i, ward, "material_trial",
                $"I mixed {mix} stiff and {8 - mix} flexible pieces. Loads one and two bent the sample {one} and {two} marks. I filed the readings for another resident.");
            return;
        }
    }

    private void VerifyMaterialsBench(MixTrial?[] trials, int ward, ResidentNeeds n)
    {
        if (trials.Length != 9) throw new InvalidDataException("Invalid materials catalogue.");
        bool Visitor(int id) => id >= 1 && id <= n.People.Length && (n.People[id - 1].SurveyedWards & (1 << ward)) != 0;
        for (int mix = 0; mix < trials.Length; mix++)
        {
            if (trials[mix] is not {} trial) continue;
            if (!Visitor(trial.AuthorId) || trial.Tick < n.EnabledAt || trial.Tick > tick || trial.StiffPieces != mix ||
                trial.AtOne != MeasureBeam(mix, 1) || trial.AtTwo != MeasureBeam(mix, 2))
                throw new InvalidDataException("Invalid materials trial or author.");
            if (trial.Review is {} r && (!Visitor(r.ReviewerId) || r.ReviewerId == trial.AuthorId ||
                r.Tick <= trial.Tick || r.Tick > tick || r.Predicted != 2 * trial.AtTwo - trial.AtOne ||
                r.Measured != MeasureBeam(mix, 3) || r.Agreed != (r.Predicted == r.Measured)))
                throw new InvalidDataException("Invalid independent materials review.");
        }
    }
}
