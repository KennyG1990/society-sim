using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Brickward.CombinedLoad;

namespace SocietySim.Cli;

public static partial class TownCommands
{
    private const int MaxPopulation = 100_000;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private const string Help = """
        Society Sim — one headless simulation process, one simulated minute per tick.
        modules       List independent game-host modules and their requirements.
        check-config MANIFEST       Check a game's module selection and authority.
        connect MANIFEST [CHECKPOINT [EXPECTED_PAYLOAD_SHA256]]       Open or verify a modular save.
        serve [--manifest FILE] [--slot FILE] [--pipe NAME] [--json]   Start the local server and operator console.
        attach [NAME]        Connect a JSON-lines adapter to the running local server.
        run      Advance, inspect the town summary, and optionally write a checkpoint.
        world    Play the unified headless town: households, waterworks, freight, paid food work and housing.
                 --population 384 --seed 41 --until 43200 [--save FILE] or --load FILE --at MINUTE --action ...
                 --action order-work activates demand-limited workshops at a settled midnight.
                 Vacant lots can be developed. --action upzone-existing --district 0..15 permits an extra dwelling at an occupied site.
                 --action develop-vacant|hold-vacant --district 0..15 sets zoning for a surveyed vacant lot.
                 --waste-routes fair|throughput|local selects how municipal crews reach district transfer points.
                 --resident-needs standard|supported activates clinic, work access, petitions and field visits.
                 --food-customs learn|observe enables witnessed food sharing in the institutional town.
                 --creative-life open|limited enables purpose and creative practice. Requires --resident-needs on first activation.
                 Found with --nature on|quiet for weather, shocks and private inquiry. Use --perception open|screened and --inquiry on|off as founding controls.
                 For the material gathering and unlisted assembly experiment, found a world with --industry gather. Compare --forming hand|learned.
                 New worlds include local workshop production. --industry local adopts it in a separate slot; --industry legacy founds the prior institutional profile.
                 New worlds include justice, freight carts, household history and research contracts. --institutions on upgrades an older save in a separate slot. --institutions legacy founds the earlier profile.
                 --action zone-parcel|unzone-parcel --tile TILE targets one surveyed property.
                 --action take-stock --resident ID --shop SHOP submits an intention for that resident’s next visit.
                 --action file-case --resident OFFICER --subject ID requires a funded officer at the station.
                 --action take-vehicle|leave-vehicle --resident ID --vehicle ID queues that resident’s decision.
                 --closure-wait on|off lets hungry shoppers wait for a refuse closure to end. Default off.
                 --household-repairs on|off lets residents commission local repairs after losing sleep. Default off.
                 --physics standard|heavy fixes gravity for supports and gravity-fed water at founding.
                 --action zone-market|unzone-market --district ID changes local grocer licensing.
                 --action audit-shop|post-shop-work|offer-shop-credit|offer-shelf-credit --shop ID selects the grocer.
                 --action audit-town-shops|allow-town-work|offer-town-credit applies the policy across town.
                 --capital local|endowed charters private payroll lenders. Endowed adds a $1.25B founding inheritance to resident 1.
                 --capital-tax 0..100 sets the public tax on collected interest for both, or only --tax-charter bank|fund.
                 --food-audit on inspects the supply chain at each missed checkout for this run.
                 --order-credit own|bank opens purchase-order counters at town groceries after a private capital charter.
                 --counter-work calendar protects time at home before the next morning. Use curfew for the matched 18:00 control.
                 --counter-work flexible lets shoppers budget completed work, care, travel and appointments before accepting extra work.
                 --counter-work on allows a customer whose shift fell through to take paid shelf work at checkout.
                 --company-stock managed lets each grocer budget wholesale orders and shelf work from its own checkout history.
                 Use purchasing or staffing to give the company just that responsibility, or legacy for the historical rules.
                 --government resident|advisory counts resident ballots on fiscal authority every seven days.
                 --action observe-enterprise|allow-enterprise|access-enterprise tests resident-founded stock services.
                 --family-coverage coordinate|usual lets co-resident parents compare care and work in active nutrition.
                 --resident-nutrition observe|existing-care|active starts prospective personal food reserves in a family town.
                 --grocer-applications observe|apply opens a town-wide stocking loan window. --grocer-credit-limit CENTS caps total advances.
                 --pickup-ages infant or dependent changes who may receive a staffed family pickup portion.
                 --child-lessons closed or open allows a school-age child to learn a household practice in person.
                 --toddler-care retain or share compares continuing care at home with a co-parent handoff after infancy.
                 --pickup-hiring observe or respond lets shops consider a paid shift after a family reports exhausted places.
                 --family-pickup adult or family lets a caregiver share one outside pickup portion with an accompanying infant.
                 --family-plans defer or open compares household plans, births and time spent caring for an infant.
                 --family-duty guardian or handoff lets families prepare meals and decide who takes over after adulthood.
                 --clinic-staff single or relief lets a ward hire additional clinic coverage after missed appointments.
                 --care-housing commute or access compares surveyed homes after repeated care access failures.
                 --care-shifts fixed or rebook tracks missed work after family care on the shared work calendar.
                 --care-cover first, replacement or contacts lets a family seek care locally or contact a known sitter.
                 --action allow-paid-care --resident GUARDIAN or withdraw-care --resident SITTER manages a household offer.
                 --action open-market-leases --district ID lets a second local shop take a vacant concession.
        world-pump   Measure publication latency. --closure-wait and --household-repairs apply at --at just as in world.
        frame    Inspect up to 64 stable resident IDs, including people outside the active group.
        land-demand  Inspect current household interest in surveyed parcels. Requires --load FILE.
        shop-supply  Inspect orders, stock, cash and freight at each grocer. Requires --load FILE.
        inspect  Read public buildings, stock and services in a rectangle of a saved district.
                 --load FILE --area X,Y,WIDTH,HEIGHT [--after TILE] [--limit 1..64]
        drop     Read a ward's timing rig and projected position: --load FILE --ward ID [--elapsed-ms N].
                 Found with --physics standard|heavy|soft and an open academy. --drops on uses the fixed test.
                 --drops choose lets residents select a test. choose-no-clock withholds the timer.
                 --drops arithmetic lets residents fit expressions from their own measured height/time pairs.
                 world --load FILE --action advance-drop-clock --elapsed-ms N commits a sub-minute clock reading.
                 world --load FILE --action catch-drop --resident ID --district ID --elapsed-ms N at release.
        academy  Read the ward papers, bench log, classes and practical uses: --load FILE [--ward 0..15].
        voice    Compile an offline dialogue packet: --load FILE --resident ID [--question TEXT].
                 Found with --nature on --library open --academia open|no-classes|field-peers|field-solo|field-circles.
                 With food pickup in a mixed district, --observe-restocks on lets shoppers wait and retry locally.
                 With active nutrition and family pickup, --guardian-food remember|respond|cooperate records first-hand missed meals.
                 With --family-field visits, --peer-school neighbors|family|solo opens child investigations.
                 With cart freight and grocer observations, --shop-exchange local|unpublished enables ward offers.
                 In a family town with home lessons, --family-field home|visits enables the household comparison.
                 --family-store shared|earmark lets families pack paid portions for later meals at home.
                 --bench-practice personal lets a taught resident repeat a published setup on the ward instrument.
                 The field modes allow independent attempts before asking a peer. --practice on|off controls survey adoption.
        library  Read the public catalogue or one field page: --load FILE [--volume ID] [--format markdown|json].
        notebook Read a resident's own observations and citations: --load FILE --resident ID [--format markdown|json].
                 Found with --nature on --library open|sealed. Sealed shelves accept deposits but withhold copies.
        why      Ask one resident for their own recorded experience.
        offers   List up to 8 current household care requests and the total available.
        cover    Cover one offered household's care while the town continues.
        compare  Compare idle and cover from identical starting conditions.
        scale    Measure one in-memory run and report rotating detail coverage and offscreen events.
        pump     Advance in bounded calls and measure how long the published view remains available.
        citywide Run households, food suppliers, district services and public gatherings together.
        district Run the unified town with metered water, farm irrigation and paid food carriers.
                 --food-contracts 1 opens shop-funded short farm and shelf shifts at --at MINUTE.
                 --action repair --district 0..15 at --at MINUTE, or --action cover-care --resident ID
                 --load FILE --until MINUTE [--save FILE] [--hash 1]
                 --housing open|closed|infill at founding; --action zone-housing|unzone-housing --district 0..15
        district-pump  Measure bounded simulation updates and view publication on the unified town.
                 Defaults to 10,000 residents, 64 detailed residents, one simulated day.
                 --policy balanced|housing|sanitation [--pickup 1] [--income 1] [--at MINUTE] [--resident ID] [--hash 0|1]
        pace     Run a connected town for a measured wall-clock window. Default: 100,000 people,
                 180 real seconds, 1,000 simulated seconds per real second, pickup and employer services enabled.
                 --seconds N --speed N [--income 0|1] [--pickup 0|1] [--policy balanced|housing|sanitation]

        Fresh town: --population N --seed N --budget N --rotation MINUTES
                    --hiring 0|1 (allow shops to buy additional labor; default 1)
        Continue:   --load FILE --until ABSOLUTE_MINUTE
        Optional:   --focus ID (applies at the next rotation, 0 releases focus), --at ABSOLUTE_MINUTE
        run, cover: --save FILE
        frame, run: --ids 1,7,12
        frame:      --area X,Y,WIDTH,HEIGHT [--after LAST_ID] for stable-ID pages at a fixed minute
        why:        --resident ID [--kind EVENT_KIND] [--event EVENT_ID]
        cover, compare: --resident ID (defaults to the first open request)
        pump:       --events 32 --ms 2 --hash 1 (hashes optional; use for small comparisons)
        Example: compare --population 96 --until 1440
        Example: frame --population 96 --until 450 --ids 1,96
        """;

    public static int Main(string[] args)
    {
        if (args is ["check-reader"] or ["check-district-reader"] or ["check-world-reader"] or ["check-social"] or ["check-culture"])
        {
            object report = args[0] switch {
                "check-social" => SocialLifeChecks.Run(), "check-culture" => TownCultureChecks.Run(),
                _ => TownReaderCheck.Run(args[0] != "check-reader", args[0] == "check-world-reader")
            };
            Console.WriteLine(JsonSerializer.Serialize(report, Json));
            return 0;
        }
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            Console.WriteLine(Help);
            return 0;
        }
        try
        {
            if (args[0] is "serve" or "attach") return OperatorServer.Run(args);
            if (args[0] is "modules" or "check-config" or "connect") return ModuleCommands.Run(args);
            var options = Parse(args);
            var result = Execute(args[0], options);
            if (result is string page)
            {
                Console.OutputEncoding = new System.Text.UTF8Encoding(false);
                Console.WriteLine(page);
            }
            else Console.WriteLine(JsonSerializer.Serialize(result, Json));
            return 0;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
                                      or InvalidDataException or UnauthorizedAccessException or JsonException
                                      or FormatException or OverflowException)
        {
            Console.Error.WriteLine(error.Message);
            return 2;
        }
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        string[] extra = args[0] switch
        {
            "run" => ["load", "save", "ids"], "frame" => ["load", "ids", "area", "after"], "why" => ["load", "resident", "event", "kind"],
            "offers" => ["load"], "cover" => ["load", "save", "resident"], "compare" => ["resident"], "scale" => [],
            "pump" => ["load", "events", "ms", "hash"],
            "drop" => ["load", "ward", "elapsed-ms"], "academy" => ["load", "ward"], "voice" => ["load", "resident", "question"],
            "library" => ["load", "volume", "format"], "notebook" => ["load", "resident", "format"],
            "inspect" => ["load", "area", "after", "limit"],
            "land-demand" => ["load"],
            "shop-supply" => ["load"],
            "world" => ["family-store", "bench-practice", "guardian-food", "observe-restocks", "peer-school", "shop-exchange", "family-field", "family-coverage", "resident-nutrition", "grocer-applications", "grocer-credit-limit", "pickup-ages", "child-lessons", "toddler-care", "pickup-hiring", "family-pickup", "family-plans", "family-duty", "clinic-staff", "care-housing", "care-shifts", "care-cover", "counter-work", "government", "company-stock", "food-audit", "order-credit", "capital", "capital-tax", "tax-charter", "load", "save", "resident", "policy", "hash", "action", "district", "waste-routes", "closure-wait", "household-repairs", "resident-needs", "creative-life", "food-customs", "institutions", "industry", "forming", "nature", "perception", "inquiry", "library", "academia", "physics", "drops", "practice", "reporting", "shop", "subject", "vehicle", "tile", "elapsed-ms"],
            "world-pump" => ["load", "events", "ms", "hash", "closure-wait", "household-repairs", "resident-needs", "creative-life", "food-customs", "institutions", "industry", "forming", "nature", "perception", "inquiry", "library", "academia", "physics", "drops", "practice", "reporting"],
            "citywide" => ["load", "save", "resident", "policy", "hash", "pickup", "income"],
            "district" => ["load", "save", "resident", "policy", "hash", "action", "district", "housing", "food-contracts", "waste-routes"],
            "district-pump" => ["load", "events", "ms", "hash"],
            "pace" => ["seconds", "speed", "policy", "pickup", "income"],
            _ => throw new ArgumentException($"Unknown command {args[0]}. Use --help for the supported commands.")
        };
        var valid = new HashSet<string>(["population", "seed", "budget", "rotation", "hiring", "at", "until", "focus"]);
        valid.UnionWith(extra);
        if (args[0] is "inspect" or "land-demand" or "shop-supply" or "library" or "notebook" or "academy" or "voice" or "drop") valid = extra.ToHashSet();
        var options = new Dictionary<string, string>();
        for (int i = 1; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || !valid.Contains(args[i][2..]))
                throw new ArgumentException($"Unexpected option {args[i]} for {args[0]}.");
            if (i + 1 >= args.Length || args[i+1].StartsWith("--", StringComparison.Ordinal) ||
                !options.TryAdd(args[i][2..], args[i+1]))
                throw new ArgumentException($"Missing value or duplicate option {args[i]}.");
        }
        if (options.ContainsKey("load") && new[] { "population", "seed", "budget", "rotation", "hiring" }.Any(options.ContainsKey))
            throw new ArgumentException("A saved town supplies its population, seed, detail policy and labor policy.");
        if (options.ContainsKey("area") && options.ContainsKey("ids") || options.ContainsKey("after") && !options.ContainsKey("area"))
            throw new ArgumentException("--area can be paginated with --after, or select specific residents with --ids.");
        if (args[0] == "pace" && (options.ContainsKey("at") || options.ContainsKey("until")))
            throw new ArgumentException("Pacing starts at founding. Choose --seconds and --speed to set its target.");
        if (options.TryGetValue("closure-wait", out var waitMode) && waitMode is not ("on" or "off"))
            throw new ArgumentException("Choose --closure-wait on|off.");
        if (options.TryGetValue("household-repairs", out var repairMode) && repairMode is not ("on" or "off"))
            throw new ArgumentException("Choose --household-repairs on|off.");
        return options;
    }

    private static int Number(Dictionary<string, string> o, string key, int fallback, int minimum = 0,
                              int maximum = int.MaxValue)
    {
        if (!o.TryGetValue(key, out var raw)) return fallback;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < minimum || n > maximum)
            throw new ArgumentException($"--{key} requires an integer in [{minimum}, {maximum}].");
        return n;
    }

    private static int[]? Requested(Dictionary<string, string> options)
    {
        if (!options.TryGetValue("ids", out var raw)) return null;
        var items = raw.Split(',');
        if (items.Length > 64) throw new ArgumentException("--ids accepts up to 64 residents.");
        return items.Select(item => int.Parse(item, CultureInfo.InvariantCulture)).ToArray();
    }

    private static CitySimulation Open(Dictionary<string, string> options, out double? loadMs)
    {
        loadMs = null;
        CitySimulation city;
        if (options.TryGetValue("load", out string? path))
        {
            long start = Stopwatch.GetTimestamp();
            city = TownSave.Read(path);
            loadMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (city.Town.Mayor != null)
                throw new InvalidDataException("Open this district with town.cmd mayor and use Load in the map.");
        }
        else
        {
            int population = Number(options, "population", 96, 1, MaxPopulation);
            int seed = Number(options, "seed", 20261129, int.MinValue);
            int budget = Number(options, "budget", Math.Min(16, population), 0, population);
            int rotation = Number(options, "rotation", 5, 1, 1440);
            city = new CitySimulation(population, seed, 0, true, new BenchMetrics(),
                options.GetValueOrDefault("capital") == "endowed" ? CitySimulation.FoundingInheritance : 0);
            city.EnableTown(budget, rotation, Number(options, "hiring", 1, 0, 1) == 1);
        }
        if (options.ContainsKey("focus"))
        {
            int focus = Number(options, "focus", 0, 0, city.LastResidentId);
            city.FocusResident(focus == 0 ? null : focus);
        }
        return city;
    }

    private static CareOffer Choose(CitySimulation city, Dictionary<string, string> options)
    {
        var offers = city.CareOffers();
        int requested = Number(options, "resident", 0, 1, city.LastResidentId);
        foreach (var offer in offers)
            if (requested == 0 || requested == offer.CaregiverId) return offer;
        throw new InvalidOperationException("No matching open request for care at this time.");
    }

    private static object Execute(string command, Dictionary<string, string> o)
    {
        var watch = Stopwatch.StartNew();
        var process = Process.GetCurrentProcess();
        var startCpu = process.TotalProcessorTime;
        bool unified = command is "world" or "world-pump";
        if (unified) command = command == "world" ? "district" : "district-pump";
        if ((command is "citywide" or "district" or "district-pump" or "pace") && !o.ContainsKey("load"))
        {
            o.TryAdd("population", command switch { "pace" => "100000", "citywide" => "10000", _ => "192" });
            o.TryAdd("budget", Math.Min(64, Number(o, "population", 10000, 1, MaxPopulation)).ToString(CultureInfo.InvariantCulture));
        }
        if (command == "pace") return Pace(o, watch, process);
        if (command == "land-demand" && !o.ContainsKey("load")) throw new ArgumentException("Choose a surveyed town save.");
        if (command == "shop-supply" && !o.ContainsKey("load")) throw new ArgumentException("Choose a saved town with shops and freight.");
        if (o.TryGetValue("capital", out var origin) && (origin is not ("local" or "endowed") || origin == "endowed" && o.ContainsKey("load")))
            throw new ArgumentException("Choose local capital on an existing town, or endowed at founding.");
        if (o.TryGetValue("tax-charter", out var charter) && (!o.ContainsKey("capital-tax") || charter is not ("bank" or "fund")))
            throw new ArgumentException("Use --tax-charter bank|fund with --capital-tax.");
        var city = Open(o, out var loadMs);
        if (command == "land-demand") return city.HousingDemand();
        if (command == "shop-supply") return city.ShopSupplyReport();
        if (command == "drop")
        {
            if (!o.ContainsKey("load") || !o.ContainsKey("ward")) throw new ArgumentException("Choose a saved town and ward.");
            return city.DropView(Number(o,"ward",0,0,15), o.ContainsKey("elapsed-ms") ? Number(o,"elapsed-ms",0,0,59999) : null);
        }
        if (command is "academy" or "voice")
        {
            if (!o.ContainsKey("load")) throw new ArgumentException("Choose a saved town.");
            if (command == "academy") return city.AcademicReport(o.ContainsKey("ward") ? Number(o,"ward",0,0,15) : null);
            if (!o.ContainsKey("resident")) throw new ArgumentException("Choose a speaker.");
            return city.AcademicVoice(Number(o,"resident",1,1,city.FoundingPopulation), o.GetValueOrDefault("question", "What have you learned?"));
        }
        if (command is "library" or "notebook")
        {
            if (!o.ContainsKey("load") || o.GetValueOrDefault("format", "markdown") is not ("markdown" or "json"))
                throw new ArgumentException("Choose a saved town and --format markdown|json.");
            if (command == "notebook" && !o.ContainsKey("resident"))
                throw new ArgumentException("Choose a resident with --resident ID.");
            return city.ReadLibrary(command == "notebook" ? Number(o, "resident", 1, 1, city.FoundingPopulation) : null,
                o.TryGetValue("volume", out _) ? Number(o, "volume", 1, 1) : null, o.GetValueOrDefault("format") == "json");
        }
        if (command == "inspect")
        {
            if (!o.ContainsKey("load") || city.Town.District == null || !o.TryGetValue("area", out string? rectangle))
                throw new ArgumentException("inspect requires --load and --area X,Y,WIDTH,HEIGHT on a district save.");
            var area = ReadArea(rectangle);
            return city.InspectDistrict(area, Number(o, "after", -1, -1, CitySimulation.MapSize * CitySimulation.MapSize - 1),
                Number(o, "limit", 64, 1, 64));
        }
        bool district = command is "district" or "district-pump";
        if (district && o.ContainsKey("load") && city.Town.District == null)
            throw new InvalidDataException("A district command needs a unified district checkpoint.");
        if (city.Town.District != null && !district && command is not ("why" or "frame" or "offers"))
            throw new ArgumentException("Continue this checkpoint with district, or inspect it using why, frame or offers.");
        int at = Number(o, "at", city.TownTick, city.TownTick);
        int defaultEnd = district || command is "compare" or "scale" or "pump" or "citywide" ? checked(at + 1440) : at;
        int until = Number(o, "until", defaultEnd, at);
        if (command == "pump") return Pump(city, at, until, o, watch, process, startCpu);
        if (command == "citywide" || district)
        {
            string? policy = o.GetValueOrDefault("policy");
            if (policy is not (null or "balanced" or "housing" or "sanitation"))
                throw new ArgumentException("Choose balanced, housing or sanitation.");
            bool hash = Number(o, "hash", 0, 0, 1) == 1;
            bool enablePickup = district || Number(o, "pickup", 0, 1, 1) == 1;
            bool enableIncome = district || Number(o, "income", 0, 0, 1) == 1;
            int id = Number(o, "resident", 1, 1, o.ContainsKey("action") ? city.FoundingPopulation : int.MaxValue);
            if (city.Town.Supply == null) city.EnableCitywide();
            if (district && city.Town.District == null)
            {
                city.EnableFoodPickup();
                city.EnableEmployerServices();
                city.EnableDistrict();
            }
            if (unified)
            {
                if (o.ContainsKey("load"))
                {
                    if (city.Town.District?.Housing == null || city.Town.District.FoodTrades == null)
                        throw new InvalidDataException("The world profile requires an existing town with land development and paid food contracts.");
                }
                else
                {
                    city.EnableWorldDevelopment(!o.ContainsKey("waste-routes"));
                    if (!o.ContainsKey("institutions") || o.GetValueOrDefault("institutions") == "on" && (o.GetValueOrDefault("industry") == "gather" || o.ContainsKey("nature")))
                    {
                        city.EnableInstitutions();
                        if (o.GetValueOrDefault("industry") == "gather") city.EnableGathering(true);
                        else if (o.GetValueOrDefault("industry", "local") == "local") city.EnableIndustry(false);
                    }
                }
                if (o.ContainsKey("nature") || o.ContainsKey("perception") || o.ContainsKey("inquiry"))
                    city.ConfigureNature(o.GetValueOrDefault("nature"), o.GetValueOrDefault("perception"),
                        o.GetValueOrDefault("inquiry"), Number(o, "seed", 20261129, int.MinValue), !o.ContainsKey("load"));
            }
            if (unified && o.GetValueOrDefault("capital") == "endowed")
            {
                if (o.GetValueOrDefault("institutions") == "on") city.EnableInstitutions();
                city.OpenPrivateCapital(true, 15);
            }
            if (o.TryGetValue("library", out var shelf))
                city.EnableLibrary(shelf, !o.ContainsKey("load"));
            if (o.TryGetValue("academia", out var school)) city.EnableAcademy(school, !o.ContainsKey("load"));
            if (o.TryGetValue("bench-practice", out var practiceMode)) city.AllowBenchPractice(practiceMode);
            if (o.TryGetValue("physics", out var physics)) city.SetFoundingPhysics(physics, !o.ContainsKey("load"), o.GetValueOrDefault("drops"));
            else if (o.ContainsKey("drops")) throw new ArgumentException("Choose physics at founding to install a timing rig.");
            if (o.TryGetValue("housing", out var zoning))
            {
                if (o.ContainsKey("load") || zoning is not ("open" or "closed" or "infill"))
                    throw new ArgumentException("Choose --housing open|closed|infill when founding the district.");
                if (zoning == "infill") city.EnableInfill(); else city.EnableParcelDevelopment(zoning == "open");
            }
            if (command == "district-pump")
            {
                if (o.ContainsKey("practice") || o.ContainsKey("industry") || o.ContainsKey("forming") || o.ContainsKey("closure-wait") || o.ContainsKey("household-repairs") || o.ContainsKey("resident-needs") || o.ContainsKey("creative-life") || o.ContainsKey("food-customs") || o.ContainsKey("institutions") || o.ContainsKey("reporting"))
                {
                    // Load the initial published frame after any decisions made at this settled minute.
                    city.AdvanceTo(at);
                    ApplyResidentServices(city, o);
                }
                return Pump(city, at, until, o, watch, process, startCpu);
            }
            city.AdvanceTo(at);
            if (o.TryGetValue("government", out var government)) city.OpenGovernment(government);
            if (policy != null) city.SetCivicPolicy(policy);
            if (o.TryGetValue("waste-routes", out var dispatch)) city.SetWasteDispatch(dispatch);
            ApplyResidentServices(city, o);
            if (o.GetValueOrDefault("capital") == "local") city.OpenPrivateCapital(false, 15);
            if (o.ContainsKey("capital-tax")) city.SetCapitalTax(Number(o, "capital-tax", 15, 0, 100), charter);
            if (o.TryGetValue("food-audit", out var audit)) city.StartCheckoutWindow(audit);
            if (o.TryGetValue("family-plans", out var familyPlans)) city.SetFamilyPlans(familyPlans);
            if (o.TryGetValue("family-pickup", out var familyPickup)) city.SetFamilyPickup(familyPickup);
            if (o.TryGetValue("toddler-care", out var toddlerCare)) city.SetToddlerCare(toddlerCare);
            if (o.TryGetValue("child-lessons", out var lessons)) city.SetChildLessons(lessons);
            if (o.TryGetValue("grocer-applications", out var applications))
                city.SetGrocerApplications(applications, o.ContainsKey("grocer-credit-limit") ? Number(o, "grocer-credit-limit", 0) : null);
            else if (o.ContainsKey("grocer-credit-limit")) throw new ArgumentException("Choose a grocer application policy with its credit limit.");
            if (o.TryGetValue("shop-exchange", out var exchange)) city.SetShopExchange(exchange);
            if (o.TryGetValue("resident-nutrition", out var nutrition)) city.SetNutrition(nutrition);
            if (o.TryGetValue("family-store", out var storePolicy)) city.SetFamilyStore(storePolicy);
            if (o.TryGetValue("family-field", out var field)) city.SetFamilyField(field);
            if (o.TryGetValue("observe-restocks",out var restocks))
            {
                if (restocks!="on") throw new ArgumentException("Choose --observe-restocks on, or omit to preserve this town's existing behavior.");
                city.ObserveRestocking();
            }
            if (o.TryGetValue("guardian-food",out var memory)) city.SetGuardianFood(memory);
            if (o.TryGetValue("peer-school", out var peers)) city.SetPeerSchool(peers);
            if (o.TryGetValue("family-coverage", out var split)) city.SetFamilyCoverage(split);
            if (o.TryGetValue("pickup-ages", out var ages)) city.SetPickupAges(ages);
            if (o.TryGetValue("pickup-hiring", out var pickupHiring)) city.SetPickupHiring(pickupHiring);
            if (o.TryGetValue("family-duty", out var familyDuty)) city.SetHouseholdDuties(familyDuty);
            if (o.TryGetValue("clinic-staff", out var staffing)) city.SetClinicStaffing(staffing);
            if (o.TryGetValue("care-cover", out var careMode)) city.EnableCareCoverage(careMode);
            if (o.TryGetValue("care-housing", out var careHomeMode)) city.EnableCareHousing(careHomeMode);
            if (o.TryGetValue("counter-work", out var counterMode)) city.AllowCounterWork(counterMode);
            if (o.TryGetValue("care-shifts", out var laterMode)) city.EnableCareShifts(laterMode);
            if (o.TryGetValue("company-stock", out var stockMode)) city.ManageCompanyStock(stockMode);
            if (o.TryGetValue("order-credit", out var orderCredit)) city.OpenGroceryOrders(orderCredit);
            if (enablePickup && !city.HasFoodPickup) city.EnableFoodPickup();
            if (enableIncome && !city.HasEmployerServices) city.EnableEmployerServices();
            if (district)
            {
                if (Number(o, "food-contracts", 0, 0, 1) == 1) city.EnableFoodTrades();
                var action = o.GetValueOrDefault("action");
                if (o.ContainsKey("elapsed-ms") && action is not ("catch-drop" or "advance-drop-clock"))
                    throw new ArgumentException("Choose a timed-drop action for --elapsed-ms.");
                if (action == "advance-drop-clock" && o.ContainsKey("elapsed-ms") && !o.ContainsKey("district"))
                    city.AdvanceDropClock(Number(o,"elapsed-ms",0,0,59999));
                else if (action == "catch-drop" && o.ContainsKey("district") && o.ContainsKey("resident") && o.ContainsKey("elapsed-ms"))
                    city.CatchDrop(id, Number(o,"district",0,0,15), Number(o,"elapsed-ms",0,0,59999));
                else if (action is ("zone-parcel" or "unzone-parcel") && o.ContainsKey("tile") && !o.ContainsKey("district"))
                    city.ZoneHousingAt(Number(o, "tile", 0, 0, CitySimulation.MapSize * CitySimulation.MapSize - 1), action == "zone-parcel");
                else if (action == "take-stock" && o.ContainsKey("shop") && o.ContainsKey("resident")) city.RequestStock(id, Number(o, "shop", 0, 0, city.ShopTiles().Length-1));
                else if (unified && action == "allow-paid-care" && o.ContainsKey("resident") && !o.ContainsKey("district")) city.PermitPaidCare(id);
                else if (unified && action == "withdraw-care" && o.ContainsKey("resident") && !o.ContainsKey("district")) city.WithdrawCare(id);
                else if (unified && action is ("observe-enterprise" or "allow-enterprise" or "access-enterprise") && !o.ContainsKey("district") && !o.ContainsKey("shop"))
                    city.SetStockEnterprises(action);
                else if (unified && action is ("audit-shop" or "post-shop-work" or "offer-shop-credit" or "offer-shelf-credit") && o.ContainsKey("shop") && !o.ContainsKey("district"))
                    city.OpenLocalTrade(Number(o, "shop", 0, 0, city.ShopTiles().Length-1), action);
                else if (unified && action is ("audit-town-shops" or "allow-town-work" or "offer-town-credit") && !o.ContainsKey("shop") && !o.ContainsKey("district"))
                    city.OpenTownTrade(action);
                else if (action == "file-case" && o.ContainsKey("resident") && o.ContainsKey("subject"))
                {
                    if (!city.SubmitCase(id, Number(o, "subject", 0, 1, city.FoundingPopulation))) throw new ArgumentException("A funded officer on duty and an independent clerk report are required.");
                }
                else if (action is ("take-vehicle" or "leave-vehicle") && o.ContainsKey("vehicle") && o.ContainsKey("resident"))
                    city.FreightVehicleIntent(id, Number(o, "vehicle", 0, 1, city.FoundingPopulation), action == "take-vehicle");
                else if (unified && action == "open-market-leases" && o.ContainsKey("district"))
                    city.AllowMarketLeases(Number(o,"district",0,0,15));
                else if (unified && action is ("zone-market" or "unzone-market") && o.ContainsKey("district"))
                    city.ZoneMarket(Number(o,"district",0,0,15), action == "zone-market");
                else if (action == "repair" && o.ContainsKey("district"))
                    city.DistrictCommand(action, Number(o, "district", 0, 0, 15));
                else if (action == "order-work" && !o.ContainsKey("district"))
                    city.EnableWorkshopOrders();
                else if (action is ("zone-housing" or "unzone-housing") && o.ContainsKey("district"))
                    city.ZoneHousing(Number(o, "district", 0, 0, 15), action == "zone-housing");
                else if (action is ("upzone-existing" or "develop-vacant" or "hold-vacant") && o.ContainsKey("district"))
                    city.ZoneHousing(Number(o, "district", 0, 0, 15), action != "hold-vacant", existing: action == "upzone-existing");
                else if (action == "cover-care" && !o.ContainsKey("district"))
                    city.CoverCare(Choose(city, o).CaregiverId);
                else if (action != null || o.ContainsKey("district"))
                    throw new ArgumentException("Choose repair, upzone-existing, develop-vacant, hold-vacant, zone-housing or unzone-housing with --district 0..15; or choose cover-care or order-work without --district.");
            }
            var observations = new List<object>();
            var wardObservations = unified ? new List<object>() : null;
            void Observe()
            {
                // Preserve the founding sample and the most recent 31 closed minutes sampled.
                if (observations.Count == 32)
                {
                    observations.RemoveAt(1);
                    wardObservations?.RemoveAt(1);
                }
                observations.Add(city.CitywideObservation());
                wardObservations?.Add(city.WardWaterObservation());
            }
            Observe();
            while (city.TownTick < until)
            {
                int next = (int)Math.Min(until, ((long)city.TownTick / 1440 + 1) * 1440);
                city.AdvanceTo(next);
                Observe();
            }
            city.VerifyTown();
            city.VerifyInvariants();
            var census = city.CityCensus();
            var town = city.TownSummary();
            var civic = city.CivicReport();
            var culture = city.CultureReport();
            var social = city.SocialSummary();
            var supply = city.SupplyReport();
            if (id > city.LastResidentId) throw new ArgumentException("The selected resident does not exist at this minute.");
            bool founder = id <= city.FoundingPopulation;
            var resident = new { personal = founder ? (object?)city.SocialResident(id) : city.OperatorResident(id), why = city.Ask(id) };
            string? digest = hash ? TownSave.Digest(city) : null;
            string? economyDigest = hash ? TownSave.EconomyDigest(city) : null;
            var householdEconomy = unified ? city.HouseholdEconomy() : null;
            var firmAccounts = unified ? city.FirmAccounts() : null;
            if (o.TryGetValue("save", out var path)) TownSave.Write(city, path);
            watch.Stop();
            process.Refresh();
            if (district)
                return new { town, census, civic, culture, social, supply, resident, observations,
                    householdEconomy, firmAccounts, capital = city.PrivateCapitalReport(), groceryOrders = city.GroceryOrderReport(), companyStock = city.CompanyStockReport(), counterWork = city.CounterWorkReport(), offDuty = city.OffDutyReport(), eveningWork = city.EveningWorkReport(), government = city.GovernmentReport(), foodAudit = city.CheckoutWindowReport(), stockServices=city.StockServicesReport(), careCoverage=city.CareCoverageReport(), careHousing=city.CareHousingReport(id), paidCare=city.Town.District?.PaidCare?.Customers.GetValueOrDefault(id), familyLife = city.FamilyLifeReport(id), toddlerCare = city.ToddlerCare, childLessons = city.ChildLearning, pickupAges = city.PickupAges, grocerApplications = city.Applications, nutrition = city.NutritionReport(id), familyCoverage = city.Division, familyPickup = city.FamilyPickupReport(id), pickupHiring = city.Town.FoodPickup?.Family?.Hiring, familyDuty = founder ? city.FamilyDutyReport(id) : null, clinicStaffing = city.Town.District?.Needs?.Staffing, needs = founder ? city.ResidentNeedsReport(id) : null, creative = founder ? city.CreativeReport(id) : null, wardObservations, loadMs,
                    nature = city.NatureReport(), justice = city.JusticeReport(), research = city.ResearchContractsReport(), industry = city.IndustryReport(), householdHistory = city.HouseholdHistoryReport(id), foodCustoms = city.FoodCustomsReport(),
                    markets = unified ? city.MarketReport() : null,
                    vehicle = o.ContainsKey("vehicle") ? city.FreightVehicle(Number(o, "vehicle", 0, 1, city.FoundingPopulation)) : null,
                    observation = observations[^1], district = city.DistrictReport(), parcels = city.ParcelReport(), infill = city.InfillReport(),
                    pickup = city.FoodPickupReport(), income = city.EmployerServiceReport(),
                    offscreenEvents = city.Town.OffscreenEvents, digest, economyDigest,
                    affinityCpuCount = Affinity(process), priorityClass = process.PriorityClass.ToString(),
                    elapsedMs = watch.Elapsed.TotalMilliseconds, cpuMs = (process.TotalProcessorTime - startCpu).TotalMilliseconds,
                    peakWorkingSetBytes = process.PeakWorkingSet64 };
            return new { town, census, civic, culture, social, supply, resident, observations,
                pickup = city.FoodPickupReport(), income = city.EmployerServiceReport(),
                offscreenEvents = city.Town.OffscreenEvents, digest, economyDigest,
                affinityCpuCount = Affinity(process), priorityClass = process.PriorityClass.ToString(),
                elapsedMs = watch.Elapsed.TotalMilliseconds, cpuMs = (process.TotalProcessorTime - startCpu).TotalMilliseconds,
                peakWorkingSetBytes = process.PeakWorkingSet64 };
        }
        city.AdvanceTo(at);
        if (command == "frame" && o.TryGetValue("area", out var text))
        {
            var area = ReadArea(text);
            int after = Number(o, "after", 0, 0, city.LastResidentId);
            var previous = o.ContainsKey("at") && at < until ? city.FrameArea(area, after) : null;
            city.AdvanceTo(until);
            var current = city.FrameArea(area, after);
            return new { current.Area, current.TotalResidents, current.After, current.NextAfter, current.Frame, previous };
        }

        if (command == "compare")
        {
            var other = Open(o, out _);
            other.AdvanceTo(at);
            var offer = Choose(city, o);
            if (TownSave.Digest(city) != TownSave.Digest(other))
                throw new InvalidOperationException("The two towns differed before the player decision.");
            other.CoverCare(offer.CaregiverId);
            city.AdvanceTo(until);
            other.AdvanceTo(until);
            city.VerifyInvariants();
            other.VerifyInvariants();
            city.VerifyTown();
            other.VerifyTown();
            return new { offer, idle = PairResult(city, offer), covered = PairResult(other, offer) };
        }
        CareOffer? selected = null;
        if (command == "cover")
        {
            var offer = Choose(city, o);
            city.CoverCare(offer.CaregiverId);
            selected = offer;
        }
        if (command == "scale") return Scale(city, until, Number(o, "focus", 0), watch, process, startCpu);
        city.AdvanceTo(until);
        if (command == "frame") return city.Frame(Requested(o));
        if (command == "why")
        {
            int resident = Number(o, "resident", 1, 1, city.LastResidentId);
            long? eventId = o.TryGetValue("event", out var id) ? long.Parse(id, CultureInfo.InvariantCulture) : null;
            if (eventId is <= 0) throw new ArgumentException("--event requires a positive event ID.");
            return city.Ask(resident, eventId, o.GetValueOrDefault("kind"));
        }
        if (command == "offers")
        {
            var offers = city.CareOffers();
            return new { tick = city.TownTick, total = offers.Length, offers = offers.Take(8) };
        }
        city.VerifyInvariants();
        city.VerifyTown();
        var summary = city.TownSummary();
        var frame = city.Frame(Requested(o));
        if (o.TryGetValue("save", out var target)) TownSave.Write(city, target);
        return new { summary, offer = selected, frame, digest = TownSave.Digest(city),
            economyDigest = TownSave.EconomyDigest(city) };
    }

    private static MapArea ReadArea(string text)
    {
        var values = text.Split(',');
        if (values.Length != 4) throw new ArgumentException("--area requires X,Y,WIDTH,HEIGHT.");
        var bounds = values.Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        return new MapArea(bounds[0], bounds[1], bounds[2], bounds[3]);
    }

    private static object PairResult(CitySimulation city, CareOffer offer) => new
    {
        town = city.TownSummary(), caregiver = city.OperatorResident(offer.CaregiverId),
        dependent = city.Ask(offer.DependentId), dependentWitness = city.Ask(offer.DependentId, kind: "care_witness"),
        economyDigest = TownSave.EconomyDigest(city)
    };

    private readonly record struct Slice(int Start, double Milliseconds);
    private static object Timing(List<Slice> measurements)
    {
        double[] times = measurements.Select(s => s.Milliseconds).Order().ToArray();
        double Quantile(double fraction) => times.Length == 0 ? 0 : times[(int)Math.Ceiling(fraction * times.Length) - 1];
        return new { samples = times.Length, p50Ms = Quantile(.5), p95Ms = Quantile(.95), p99Ms = Quantile(.99),
            maxMs = Quantile(1), worstSliceStart = measurements.Count == 0 ? (int?)null :
                measurements.MaxBy(s => s.Milliseconds).Start };
    }

    private static void ApplyResidentServices(CitySimulation city, Dictionary<string, string> options)
    {
        if (options.TryGetValue("resident-needs", out var access)) city.SetResidentNeeds(access);

        if (options.TryGetValue("institutions", out var institutions))
        {
            if (institutions == "on") city.EnableInstitutions();
            else if (institutions != "legacy" || city.Town.District?.Justice != null)
                throw new ArgumentException("Choose on to upgrade, or legacy for an earlier city without institutions.");
        }
        if (options.TryGetValue("industry", out var industry))
        {
            if (industry == "gather") city.EnableGathering(!options.ContainsKey("load"));
            else if (industry == "local" && city.Town.District?.Justice?.Research?.Industry?.Assemblies == null)
                city.EnableIndustry(options.ContainsKey("load"));
            else if (industry != "legacy" || city.IndustryReport() != null)
                throw new ArgumentException("Choose gather, local or legacy when founding a town. Loaded production profiles retain their materials and tools.");
        }
        else if (!options.ContainsKey("load") && city.Town.District?.Justice != null) city.EnableIndustry(false);
        if (options.TryGetValue("practice", out var practice)) city.SetAcademicPractice(practice);
        if (options.TryGetValue("forming", out var forming)) city.SetForming(forming);
        if (options.TryGetValue("food-customs", out var customs)) city.SetFoodCustoms(customs);
        if (options.TryGetValue("creative-life", out var materials)) city.SetCreativeLife(materials);
        if (options.TryGetValue("reporting", out var reporting)) city.SetReporting(reporting);
        if (options.TryGetValue("closure-wait", out var wait)) city.SetClosureWait(wait == "on");
        if (options.TryGetValue("household-repairs", out var repairs)) city.SetHouseholdRepairs(repairs == "on");
    }

    private static int? Affinity(Process process) =>
        OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            ? BitOperations.PopCount((ulong)(nuint)process.ProcessorAffinity) : null;

    private static object Pump(CitySimulation city, int at, int until, Dictionary<string, string> options,
                               Stopwatch watch, Process process, TimeSpan startCpu)
    {
        int maxEvents = Number(options, "events", 32, 1);
        double ms = double.Parse(options.GetValueOrDefault("ms", "2"), CultureInfo.InvariantCulture);
        if (!double.IsFinite(ms) || ms <= 0 || ms > 1000) throw new ArgumentException("--ms must be in (0,1000].");
        bool hash = Number(options, "hash", 0, 0, 1) == 1;
        int count = Math.Min(64, city.TownPopulation);
        var ids = Enumerable.Range(0, count).Select(i => (int)((long)i * city.TownPopulation / count + 1)).ToArray();
        var session = new TownSession(city, ids);
        if (session.LatestFrame.Residents is IList<TownActor> list)
        {
            bool blocked = false;
            try { list[0] = list[0]; }
            catch (NotSupportedException) { blocked = true; }
            if (!blocked) throw new InvalidOperationException("One renderer client could edit another client's frame.");
        }
        var times = new List<Slice>();
        var publicationTimes = new List<Slice>();
        var viewReadTimes = new List<Slice>();
        int yielded = 0, completions = 0, maxObservedEvents = 0, budgetOverruns = 0;
        long processed = 0;
        void Target(int target, bool measure)
        {
            var previous = session.LatestFrame;
            long requestedAt = Stopwatch.GetTimestamp();
            while (true)
            {
                long began = Stopwatch.GetTimestamp();
                var result = session.AdvanceSlice(target, maxEvents, ms);
                double elapsed = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                long readAt = Stopwatch.GetTimestamp();
                var view = session.LatestFrame;
                double readMs = Stopwatch.GetElapsedTime(readAt).TotalMilliseconds;
                int expectedTick = result.Complete ? target : previous.Tick;
                if (view.Tick != expectedTick || result.PublishedTick != expectedTick ||
                    !result.Complete && !ReferenceEquals(previous, view) || view.Residents.Count != count ||
                    result.Events > maxEvents || !result.Complete && result.Events == 0)
                    throw new InvalidOperationException("Town session violated the publication or event budget contract.");
                if (measure)
                {
                    times.Add(new(previous.Tick, elapsed));
                    viewReadTimes.Add(new(previous.Tick, readMs));
                    if (result.Complete)
                        publicationTimes.Add(new(previous.Tick, Stopwatch.GetElapsedTime(requestedAt).TotalMilliseconds));
                    processed += result.Events;
                    maxObservedEvents = Math.Max(maxObservedEvents, result.Events);
                    if (elapsed > ms) budgetOverruns++;
                    if (result.Complete) completions++; else yielded++;
                }
                if (result.Complete) return;
            }
        }
        if (at > city.TownTick) Target(at, false);
        while (session.LatestFrame.Tick < until)
        {
            int tick = session.LatestFrame.Tick;
            Target(tick + Math.Min(5, until - tick), true);
        }
        city.VerifyTown();
        city.VerifyInvariants();
        var summary = city.TownSummary();
        watch.Stop();
        process.Refresh();
        return new { summary, startTick = at, publishedTick = session.LatestFrame.Tick, trackedResidents = count,
            sliceMinutes = 5, maxEvents, maxMilliseconds = ms, maxObservedEvents, processedEvents = processed,
            yieldedCalls = yielded, completedTargets = completions, overTimeBudgetCalls = budgetOverruns,
            callTiming = Timing(times), publicationTiming = Timing(publicationTimes), viewReadTiming = Timing(viewReadTimes),
            completeFrameOnly = true, affinityCpuCount = Affinity(process),
            priorityClass = process.PriorityClass.ToString(), elapsedMs = watch.Elapsed.TotalMilliseconds,
            cpuMs = (process.TotalProcessorTime - startCpu).TotalMilliseconds, peakWorkingSetBytes = process.PeakWorkingSet64,
            economyDigest = hash ? TownSave.EconomyDigest(city) : null, digest = hash ? TownSave.Digest(city) : null };
    }

    private static object Scale(CitySimulation city, int until, int focus, Stopwatch watch, Process process, TimeSpan startCpu)
    {
        var ticks = new List<Slice>();
        var frames = new List<Slice>();
        var areas = new List<Slice>();
        double? firstAreaMs = null;
        var sampleIds = new int[Math.Min(city.TownPopulation, 64)];
        int next = 0, peakActive = city.Town!.ActiveIds.Length;
        while (city.TownTick < until)
        {
            int start = city.TownTick;
            long begin = Stopwatch.GetTimestamp();
            city.AdvanceTo(start + Math.Min(5, until - start));
            ticks.Add(new(start, Stopwatch.GetElapsedTime(begin).TotalMilliseconds));
            peakActive = Math.Max(peakActive, city.Town.ActiveIds.Length);
            for (int i = 0; i < sampleIds.Length; i++)
            {
                sampleIds[i] = next + 1;
                next = (next + 1) % city.TownPopulation;
            }
            begin = Stopwatch.GetTimestamp();
            _ = city.Frame(sampleIds);
            frames.Add(new(start, Stopwatch.GetElapsedTime(begin).TotalMilliseconds));
            // Pan over 8-by-8 blocks. Time first index construction separately from later reads.
            int n = ticks.Count;
            var area = new MapArea(n * 7 % 33, n * 11 % 33, 8, 8);
            begin = Stopwatch.GetTimestamp();
            _ = city.FrameArea(area);
            var elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            if (firstAreaMs is null) firstAreaMs = elapsed; else areas.Add(new(start, elapsed));
        }
        city.VerifyInvariants();
        city.VerifyTown();
        var town = city.Town!;
        var visits = town.VisitsByResident;
        var background = visits.Where((n, i) => i + 1 != focus).ToArray();
        var summary = city.TownSummary();
        watch.Stop();
        process.Refresh();
        int? affinityCpuCount = Affinity(process);
        return new { summary, town.Rotations, town.DetailVisits, currentDetailed = town.ActiveIds.Length, peakActive,
            seenInDetail = visits.Count(n => n > 0), minVisits = visits.Min(), maxVisits = visits.Max(),
            backgroundMinVisits = background.Length > 0 ? (int?)background.Min() : null,
            backgroundMaxVisits = background.Length > 0 ? (int?)background.Max() : null,
            town.OffscreenEvents, town.OffscreenExamples, sliceMinutes = 5, advanceTiming = Timing(ticks),
            projectedActorsPerSlice = sampleIds.Length, projectionTiming = Timing(frames),
            viewportInitialMs = firstAreaMs, warmedViewportTiming = Timing(areas),
            affinityCpuCount, availableProcessors = Environment.ProcessorCount,
            priorityClass = process.PriorityClass.ToString(),
            elapsedMs = watch.Elapsed.TotalMilliseconds, cpuMs = (process.TotalProcessorTime - startCpu).TotalMilliseconds,
            peakWorkingSetBytes = process.PeakWorkingSet64 };
    }
}
