using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// The 12 official Stationeers universe factions (matching Stationpedia Factions lore).
    /// Stored by stable string key in XML packs and persisted cleanly alongside contracts.
    /// </summary>
    public enum MsrFactionId
    {
        None             = 0,
        ODA              = 1,
        Xigo             = 2,
        Hiiragi          = 3,
        Sinotai          = 4,
        ExMin            = 5,
        RecursoEspaciais = 6,
        Agrizero         = 7,
        AsuraBiomedia    = 8,
        TKSystems        = 9,
        CHAC             = 10,
        GeFabrik         = 11,
        Norsec           = 12
    }

    /// <summary>
    /// Rich lore &amp; visual identity metadata for one official Stationeers Faction.
    /// Loaded from <c>Contracts/factions.xml</c> (with embedded defaults &amp; custom XML overrides).
    /// </summary>
    public sealed class MsrFactionDef
    {
        public readonly MsrFactionId Id;
        public readonly string Key;
        public readonly string DisplayName;
        public readonly string ShortTag;
        public readonly string Slug;
        public readonly string AccentHex;
        public readonly Vector4 AccentColor;
        public readonly string Tagline;
        public readonly string LoreSummary;
        public readonly MsrHostingPathKind PrimaryPath;
        public readonly MsrHostingPathKind SecondaryPath;

        public MsrFactionDef(
            MsrFactionId id,
            string key,
            string displayName,
            string shortTag,
            string slug,
            string accentHex,
            string tagline,
            string loreSummary,
            MsrHostingPathKind primaryPath,
            MsrHostingPathKind secondaryPath)
        {
            Id = id;
            Key = key ?? id.ToString();
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? Key : displayName.Trim();
            ShortTag = string.IsNullOrWhiteSpace(shortTag) ? Key.ToUpperInvariant() : shortTag.Trim().ToUpperInvariant();
            Slug = string.IsNullOrWhiteSpace(slug) ? ShortTag.ToLowerInvariant() : slug.Trim().ToLowerInvariant();
            AccentHex = string.IsNullOrWhiteSpace(accentHex) ? "#E88B38" : accentHex.Trim();
            AccentColor = ParseHexColor(AccentHex);
            Tagline = tagline ?? string.Empty;
            LoreSummary = loreSummary ?? string.Empty;
            PrimaryPath = primaryPath;
            SecondaryPath = secondaryPath;
        }

        public static Vector4 ParseHexColor(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex))
                return new Vector4(0.91f, 0.55f, 0.22f, 1f);

            string s = hex.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal))
                s = s.Substring(1);

            if (s.Length == 6 &&
                int.TryParse(s.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out int r) &&
                int.TryParse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out int g) &&
                int.TryParse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out int b))
            {
                return new Vector4(r / 255f, g / 255f, b / 255f, 1f);
            }
            return new Vector4(0.91f, 0.55f, 0.22f, 1f);
        }
    }

    /// <summary>
    /// Registry for the 12 official Stationeers Factions, including alias resolution and
    /// seamless legacy client-name fallback for pre-0.7.0 saves.
    /// </summary>
    public static class MsrFactionCatalog
    {
        public const int FactionCount = 12;

        private static readonly MsrFactionDef[] _byEnumIndex = new MsrFactionDef[13];
        private static readonly List<MsrFactionDef> _ordered = new List<MsrFactionDef>(12);
        private static readonly Dictionary<string, MsrFactionId> _aliases =
            new Dictionary<string, MsrFactionId>(StringComparer.OrdinalIgnoreCase);

        static MsrFactionCatalog()
        {
            RegisterAliases();
            ResetToBuiltInDefaults();
        }

        private static void RegisterAliases()
        {
            _aliases.Clear();
            void Add(MsrFactionId id, params string[] names)
            {
                _aliases[id.ToString()] = id;
                for (int i = 0; i < names.Length; i++)
                    _aliases[names[i]] = id;
            }

            Add(MsrFactionId.ODA,              "oda", "offworld development agency");
            Add(MsrFactionId.Xigo,             "xigo", "xigo corp");
            Add(MsrFactionId.Hiiragi,          "hiiragi", "hiiragi communications", "hiir");
            Add(MsrFactionId.Sinotai,          "sinotai", "sino");
            Add(MsrFactionId.ExMin,            "exmin", "exmn");
            Add(MsrFactionId.RecursoEspaciais, "recurso", "recurso espaciais", "recurso_espaciais", "recr");
            Add(MsrFactionId.Agrizero,         "agrizero", "agri");
            Add(MsrFactionId.AsuraBiomedia,    "asura", "asura biomedia", "asura_biomedia", "asur");
            Add(MsrFactionId.TKSystems,        "tk", "tk systems", "tk_systems", "tks", "tanzanian kinetic systems");
            Add(MsrFactionId.CHAC,             "chac");
            Add(MsrFactionId.GeFabrik,         "gefabrik", "gewehrfabrik", "gewehrfabrik gmbh", "gefb");
            Add(MsrFactionId.Norsec,           "norsec", "northern security systems", "nrsc");
        }

        internal static void ResetToBuiltInDefaults()
        {
            Array.Clear(_byEnumIndex, 0, _byEnumIndex.Length);
            _ordered.Clear();

            Register(new MsrFactionDef(
                MsrFactionId.ODA, "ODA", "ODA", "ODA", "oda", "#F28C28",
                "Offworld Development Agency — UN Space Authority",
                "Created in 2070CE by a revamped United Nations to keep humanity expanding into space. Inaugurated the pragmatic Stationeer Program in 2095 and maintains core colonial infrastructure.",
                MsrHostingPathKind.CloudVms, MsrHostingPathKind.ScientificSims));

            Register(new MsrFactionDef(
                MsrFactionId.Xigo, "Xigo", "Xigo", "XIGO", "xigo", "#CBD5E1",
                "Trans-Industry Data, Distribution & Production Giant",
                "Started as a price-comparison site before absorbing data, distribution, and mass production across every sector. Analysts estimate Xigo employs over 1.5% of humanity.",
                MsrHostingPathKind.CloudVms, MsrHostingPathKind.FinancialTrading));

            Register(new MsrFactionDef(
                MsrFactionId.Hiiragi, "Hiiragi", "Hiiragi", "HIIR", "hiir", "#EF4444",
                "Trans-Solar Telecommunications & PCD Network",
                "Founded by Noboru Hiiragi after the 2110s economic bubble. Runs the Solar System's dominant offworld telecom backbone and dominates Personal Communication Devices (PCDs).",
                MsrHostingPathKind.MediaEntertainment, MsrHostingPathKind.CloudVms));

            Register(new MsrFactionDef(
                MsrFactionId.Sinotai, "Sinotai", "Sinotai", "SINO", "sino", "#DC2626",
                "State-Corporate Offworld Superpower",
                "The sole traditional state entity to survive offworld politics — first humans on Mars, first gigawatt offworld grid, first orbital fuel refinery, and deep Manaus elevator ties with Recurso.",
                MsrHostingPathKind.FinancialTrading, MsrHostingPathKind.CloudVms));

            Register(new MsrFactionDef(
                MsrFactionId.ExMin, "ExMin", "ExMin", "EXMN", "exmn", "#F59E0B",
                "Swiss-German Deep-Space Rare-Earth Pioneer",
                "Formed in 2095 after the Sisyphus Mars disaster banned asteroid shifting. First to exploit the Manaus Space Elevator and now synonymous with rare-earth extraction and Lorenz mass-spectrometry.",
                MsrHostingPathKind.ScientificSims, MsrHostingPathKind.CadRendering));

            Register(new MsrFactionDef(
                MsrFactionId.RecursoEspaciais, "RecursoEspaciais", "Recurso Espaciais", "RECR", "recr", "#EAB308",
                "Brazilian Bulk Minerals & Manaus Elevator Giant",
                "Industrial behemoth controlling bulk offworld minerals and holding deep political clout over the Manaus Space Elevator. Pragmatic and fast-moving — 'in space, we all live in glass houses.'",
                MsrHostingPathKind.FinancialTrading, MsrHostingPathKind.ColdStorage));

            Register(new MsrFactionDef(
                MsrFactionId.Agrizero, "Agrizero", "Agrizero", "AGRI", "agri", "#3B82F6",
                "Offworld Agricultural Biotech & Bio-Factories",
                "Born from 21st-century environmental crises to feed a projected 1 million humans in space via Asteroid Belt vertical bio-factories supplying ODA, Sinotai, and ExMin.",
                MsrHostingPathKind.ScientificSims, MsrHostingPathKind.CloudVms));

            Register(new MsrFactionDef(
                MsrFactionId.AsuraBiomedia, "AsuraBiomedia", "Asura Biomedia", "ASUR", "asur", "#38BDF8",
                "Biotech, Pharma & Colonial Healthcare — 'We're in you'",
                "Founded by Mumbai trillionaire Ashan Gurwaja, swallowing smaller biotech firms until running entire hospitals, cryo-genetics archives, and pharmaceutical supply chains.",
                MsrHostingPathKind.ColdStorage, MsrHostingPathKind.ScientificSims));

            Register(new MsrFactionDef(
                MsrFactionId.TKSystems, "TKSystems", "TK Systems", "TKS", "tks", "#0EA5E9",
                "Tanzanian Kinetic Systems — High-Speed Chute Automation",
                "Pivoted from brute-force defense ordnance to Africa's premier high-speed goods conveyors and chute networks out of Kigamboni, frequently partnering with CHAC.",
                MsrHostingPathKind.CadRendering, MsrHostingPathKind.CloudVms));

            Register(new MsrFactionDef(
                MsrFactionId.CHAC, "CHAC", "CHAC", "CHAC", "chac", "#F43F5E",
                "Armorer to the Solar System — Modular 3D Fabrication",
                "Founded in 2085 to supply Sinotai's space forces with durable, mass-printable modular equipment built around pragmatic component reuse.",
                MsrHostingPathKind.CadRendering, MsrHostingPathKind.BlackBoxDefense));

            Register(new MsrFactionDef(
                MsrFactionId.GeFabrik, "GeFabrik", "GeFabrik", "GEFB", "gefb", "#FB7185",
                "Gewehrfabrik GmbH — Obsessive 10-Year Precision Engineering",
                "Founded by European master armorers after the 2030s collapse. Legendary for 10-year zero-defect qualification suites and zero sense of humor.",
                MsrHostingPathKind.CadRendering, MsrHostingPathKind.BlackBoxDefense));

            Register(new MsrFactionDef(
                MsrFactionId.Norsec, "Norsec", "Norsec", "NRSC", "nrsc", "#14B8A6",
                "Northern Security Systems — Defense, Transports & Robotics",
                "Builds ODA's core orbital transport systems, rumored to hold a stake in ExMin and exploit Zrillian engineering in RTGs, Longsleep cryotubes, and experimental robotics.",
                MsrHostingPathKind.BlackBoxDefense, MsrHostingPathKind.AiTrainingHosting));
        }

        internal static void Register(MsrFactionDef def)
        {
            if (def == null || def.Id == MsrFactionId.None) return;
            int idx = (int)def.Id;
            if (idx < 1 || idx >= _byEnumIndex.Length) return;

            bool existed = _byEnumIndex[idx] != null;
            _byEnumIndex[idx] = def;
            if (!existed)
            {
                _ordered.Add(def);
                _ordered.Sort((a, b) => ((int)a.Id).CompareTo((int)b.Id));
            }
            else
            {
                for (int i = 0; i < _ordered.Count; i++)
                {
                    if (_ordered[i].Id == def.Id)
                    {
                        _ordered[i] = def;
                        break;
                    }
                }
            }
            _aliases[def.Key] = def.Id;
            _aliases[def.DisplayName] = def.Id;
            _aliases[def.ShortTag] = def.Id;
        }

        public static IReadOnlyList<MsrFactionDef> All
        {
            get
            {
                MsrContractXmlLoader.EnsureLoaded();
                return _ordered;
            }
        }

        public static MsrFactionDef Get(MsrFactionId id)
        {
            MsrContractXmlLoader.EnsureLoaded();
            int idx = (int)id;
            if (idx >= 1 && idx < _byEnumIndex.Length && _byEnumIndex[idx] != null)
                return _byEnumIndex[idx];
            return _byEnumIndex[(int)MsrFactionId.ODA];
        }

        public static bool TryParse(string raw, out MsrFactionId id)
        {
            id = MsrFactionId.None;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string clean = raw.Trim();
            if (_aliases.TryGetValue(clean, out id))
                return true;
            if (Enum.TryParse(clean, true, out MsrFactionId parsed) && parsed != MsrFactionId.None)
            {
                id = parsed;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves a canonical Stationeers Faction for both new contracts and legacy v0.6.x
        /// saved contracts (preserving full backwards compatibility for old saves).
        /// </summary>
        public static MsrFactionId ResolveFaction(MsrFactionId explicitFaction, string clientName, MsrHostingPathKind path)
        {
            if (explicitFaction != MsrFactionId.None)
                return explicitFaction;
            if (!string.IsNullOrWhiteSpace(clientName) && TryParse(clientName, out MsrFactionId parsed))
                return parsed;

            if (!string.IsNullOrWhiteSpace(clientName))
            {
                string low = clientName.ToLowerInvariant();
                if (low.Contains("hydropon") || low.Contains("seed") || low.Contains("terra") || low.Contains("agri"))
                    return MsrFactionId.Agrizero;
                if (low.Contains("bio") || low.Contains("genet") || low.Contains("cryo") || low.Contains("asura"))
                    return MsrFactionId.AsuraBiomedia;
                if (low.Contains("min") || low.Contains("vulcan") || low.Contains("vesta") || low.Contains("exmin"))
                    return MsrFactionId.ExMin;
                if (low.Contains("freight") || low.Contains("belt") || low.Contains("recurso") || low.Contains("port"))
                    return MsrFactionId.RecursoEspaciais;
                if (low.Contains("media") || low.Contains("cast") || low.Contains("broadcast") || low.Contains("vr") || low.Contains("cinema") || low.Contains("sports") || low.Contains("comms"))
                    return MsrFactionId.Hiiragi;
                if (low.Contains("robot") || low.Contains("defense") || low.Contains("enclave") || low.Contains("sentinel") || low.Contains("aegis") || low.Contains("bastion") || low.Contains("norsec"))
                    return MsrFactionId.Norsec;
                if (low.Contains("fabricat") || low.Contains("foundry") || low.Contains("drydock"))
                    return MsrFactionId.TKSystems;
                if (low.Contains("quant") || low.Contains("clearing") || low.Contains("reserve") || low.Contains("sinotai"))
                    return MsrFactionId.Sinotai;
                if (low.Contains("habitat") || low.Contains("civic") || low.Contains("oda"))
                    return MsrFactionId.ODA;
            }

            switch (path)
            {
                case MsrHostingPathKind.CloudVms:           return MsrFactionId.ODA;
                case MsrHostingPathKind.ScientificSims:     return MsrFactionId.ExMin;
                case MsrHostingPathKind.ColdStorage:        return MsrFactionId.AsuraBiomedia;
                case MsrHostingPathKind.AiTrainingHosting:  return MsrFactionId.Norsec;
                case MsrHostingPathKind.FinancialTrading:   return MsrFactionId.Sinotai;
                case MsrHostingPathKind.MediaEntertainment: return MsrFactionId.Hiiragi;
                case MsrHostingPathKind.CadRendering:       return MsrFactionId.TKSystems;
                case MsrHostingPathKind.BlackBoxDefense:    return MsrFactionId.Norsec;
                default:                                    return MsrFactionId.Xigo;
            }
        }
    }
}
