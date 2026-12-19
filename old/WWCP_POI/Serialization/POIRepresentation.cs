using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json.Linq;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.MetrologicalCBOR;

namespace cloud.charging.open.protocols.WWCP.POI;

/// <summary>
/// Canonical POI representations and content identifiers shared by JSON and CBOR.
/// </summary>
public static class POIRepresentation
{
    [ThreadStatic]
    private static Int32 untaggedSerializationDepth;

    /// <summary>
    /// Compute both identifiers from the complete immutable POI content.
    /// </summary>
    public static ImmutableArray<ETag> GetETags(IImmutablePOI value)
    {
        var json = Content(value);
        return Tags(json, Kind(value));
    }

    /// <summary>
    /// Serialize immutable POI content with its two content identifiers.
    /// Select HEX or Base64 digest text; independently include current statuses and revision metadata.
    /// </summary>
    public static JObject ToJSONWithETags(this IImmutablePOI value, Boolean IncludeRuntime = false,
                                          ETagDigestEncoding DigestEncoding = ETagDigestEncoding.HEX,
                                          Boolean IncludeVersionMetadata = false)
    {
        if (IncludeRuntime && value is RoamingNetworkDataSnapshot)
            throw new ArgumentException("A static DataSnapshot has no runtime state. Export a RoamingNetwork to include current statuses.", nameof(IncludeRuntime));
        var kind = Kind(value);
        var snapshot = value as RoamingNetworkDataSnapshot ?? (value as RoamingNetwork)?.DataSnapshot;
        var childETags = snapshot?.ChildETags;
        var json = Document(value, IncludeRuntime);
        Prepare(json, kind, IncludeRuntime, IncludeVersionMetadata);
        Visit(json, kind, "", (document, type, path) =>
        {
            if (path.Length > 0 && !TaggedKinds.Contains(type)) return;
            // A network's authoritative static snapshot already owns these two immutable digests.
            // Revision metadata and runtime overlays never enter their content identity.
            if (path.Length == 0 && (value is RoamingNetwork or RoamingNetworkDataSnapshot))
            {
                document[POIContentProfile.PropertyName] = POIContentProfile.Id;
                document["ETags"] = TagsJSON(value.ETags, DigestEncoding);
                return;
            }
            // Prepare has already stripped static transport bookkeeping from the whole document.
            // Visit is preorder: this node and its descendants have no newly attached tags yet.
            // Hash the prepared subtree before adding its declarations, avoiding a second copy/pass.
            if (childETags is null || !childETags.TryGet(type, path, out var tags))
            {
                var staticContent = document;
                if (IncludeRuntime || (IncludeVersionMetadata && type == nameof(RoamingNetwork)))
                {
                    staticContent = (JObject) document.DeepClone();
                    Prepare(staticContent, type, false);
                }
                tags = Tags(staticContent, type);
                childETags?.Add(type, path, tags);
            }
            document[POIContentProfile.PropertyName] = POIContentProfile.Id;
            document["ETags"] = TagsJSON(tags, DigestEncoding);
        });
        return json;
    }

    /// <summary>
    /// Return the exact canonical JSON bytes used for the JSON ETag, without ETags or runtime data.
    /// </summary>
    public static Byte[] ToCanonicalJSON(this IImmutablePOI value)
        => CanonicalJSON.ToUTF8Bytes(Content(value));

    /// <summary>
    /// Return the exact deterministic CBOR bytes used for the CBOR ETag, without ETags or runtime data.
    /// </summary>
    public static Byte[] ToCanonicalCBOR(this IImmutablePOI value)
        => Encode(Content(value), Kind(value));

    /// <summary>
    /// Serialize a POI document as deterministic CBOR, including its ETag array.
    /// Measurements use Styx metrological tag 44252; runtime and revision metadata are independent options.
    /// </summary>
    public static Byte[] ToCBOR(this IImmutablePOI value, Boolean IncludeRuntime = false,
                                Boolean IncludeVersionMetadata = false)
        => Encode(value.ToJSONWithETags(IncludeRuntime, IncludeVersionMetadata: IncludeVersionMetadata), Kind(value));

    /// <summary>
    /// Decode and reconstruct a POI value with the same parser and parent context as JSON.
    /// Supplied ETags must match the reconstructed immutable content.
    /// </summary>
    public static T ParseCBOR<T>(ReadOnlySpan<Byte> data, Func<JObject, T> parser)
        where T : IImmutablePOI
    {
        ArgumentNullException.ThrowIfNull(parser);
        var json = CBORJSON.ToJSON(ConvertETagCBOR(CBORValue.Parse(data), Kind(typeof(T)), false)) as JObject ??
                   throw new ArgumentException("A POI CBOR document must be a map with text property names.", nameof(data));
        return ParseJSON(json, parser);
    }

    /// <summary>
    /// Reconstruct a complete POI JSON representation and check its declared ETags.
    /// </summary>
    public static T ParseJSON<T>(JObject json, Func<JObject, T> parser) where T : IImmutablePOI
    {
        ArgumentNullException.ThrowIfNull(parser);
        json = (JObject) json.DeepClone();
        var kind = Kind(typeof(T));
        var declarations = ReadDeclarations(json, kind);
        RemoveETags(json, kind);
        var value = parser(json);
        if (value is not (RoamingNetwork or RoamingNetworkDataSnapshot))
        {
            var projection = WithoutETags(() => POIJSON.Document(value));
            var content = POISnapshotRepresentation.CompleteImport(json, projection, kind);
            if (Enum.TryParse<InfrastructureEntityType>(kind, out var type))
                content = MetrologyJson.NormalizeHierarchy(content, type);
            MetrologyJson.NormalizeReadings(content, kind);
            NormalizeStaticTimestamps(content, kind);
            POISnapshotRepresentation.Bind(value, content);
        }
        ValidateDeclarations(declarations, Document(value), Kind(value));
        return value;
    }

    /// <summary>
    /// Try to decode a POI value and validate its content identifiers.
    /// </summary>
    public static Boolean TryParseCBOR<T>(ReadOnlySpan<Byte> data, Func<JObject, T> parser,
                                          [NotNullWhen(true)] out T? value,
                                          [NotNullWhen(false)] out String? error)
        where T : class, IImmutablePOI
    {
        try
        {
            value = ParseCBOR(data, parser);
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            value = null;
            error = exception.Message;
            return false;
        }
    }

    /// <summary>
    /// Attach the immutable content identifiers to an existing JSON view.
    /// The identifiers always describe the full POI content, irrespective of expansion options.
    /// </summary>
    internal static JObject AddETags(IImmutablePOI value, JObject json)
    {
        if (untaggedSerializationDepth == 0)
        {
            json[POIContentProfile.PropertyName] = POIContentProfile.Id;
            json["ETags"] = TagsJSON(value.ETags);
        }
        return json;
    }

    private static JObject Content(IImmutablePOI value)
    {
        var json = Document(value);
        Prepare(json, Kind(value), false);
        return json;
    }

    private static ImmutableArray<ETag> Tags(JObject json, String kind)
    {
        var canonicalJSON = CanonicalJSON.ToUTF8Bytes(json);
        return [ETag.Compute(ETagFormat.JSON, canonicalJSON),
                ETag.Compute(ETagFormat.CBOR, Encode(json, kind, canonicalJSON))];
    }

    private static JArray TagsJSON(IEnumerable<ETag> tags, ETagDigestEncoding encoding = ETagDigestEncoding.HEX)
        => new(tags.Select(tag => tag.ToJSON(encoding)));

    private static Byte[] Encode(JObject json, String kind, Byte[]? canonicalJSON = null)
    {
        ValidateMeasurements(json, kind);
        var bytes = canonicalJSON ?? CanonicalJSON.ToUTF8Bytes(json);
        using var document = System.Text.Json.JsonDocument.Parse(bytes, new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 });
        var output = new System.Buffers.ArrayBufferWriter<Byte>();
        new POICBORWriter(output).Write(document.RootElement, kind);
        return output.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Emit a prepared static snapshot into an archive without a complete POI CBOR buffer.
    /// All semantic codec and remaining reader-depth checks precede its first output byte.
    /// </summary>
    internal static void WriteArchiveCBOR(IImmutablePOI value, System.Buffers.IBufferWriter<Byte> output,
                                         Int32 remainingDepth)
    {
        var kind = Kind(value);
        var json = value.ToJSONWithETags(IncludeVersionMetadata: true);
        ValidateMeasurements(json, kind);
        var bytes = CanonicalJSON.ToUTF8Bytes(json);
        using var document = System.Text.Json.JsonDocument.Parse(bytes, new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 });
        var readings = new POICBORReadingCache();
        new POICBORPreflight(remainingDepth, readings).Validate(document.RootElement, kind);
        new POICBORWriter(output, readings).Write(document.RootElement, kind);
    }

    private static void ValidateMeasurements(JObject json, String kind)
    {
        // Preserve validation order before canonical JSON rejects unsupported customer values.
        Visit(json, kind, "", (document, type, path) =>
        {
            foreach (var property in document.Properties())
                if (property.Value.Type == JTokenType.String && IsMeasurement(type, property.Name) &&
                    !MetrologicalValue.TryParse(property.Value.Value<String>()!, out _, out var error))
                    throw new ArgumentException($"{path}/{property.Name}: cannot encode a Styx metrological value: {error}");
        });
        VisitPairs(json, kind, (pair, path) =>
        {
            if (pair[1].Type == JTokenType.String &&
                !MetrologicalValue.TryParse(pair[1].Value<String>()!, out _, out var error))
                throw new ArgumentException($"{path}/1: cannot encode a Styx metrological value: {error}");
        });
    }

    // Convert only schema-owned ETag arrays. Customer fields with the same name stay untouched.
    private static CBORValue ConvertETagCBOR(CBORValue value, String kind, Boolean toBinary)
    {
        if (value.Kind != CBORValueKind.Map) return value;
        var entries = new List<KeyValuePair<CBORValue, CBORValue>>();
        foreach (var entry in value.AsMap())
        {
            var converted = entry.Value;
            if (entry.Key.TryGetText(out var field))
            {
                if (field == "ETags")
                {
                    if (converted.Kind != CBORValueKind.Array || converted.Count != 2)
                        throw new ArgumentException("ETags: expected the JSON and CBOR identifier arrays.");
                    var tags = converted.AsArray().Select(item => toBinary ? ETag.Parse(CBORJSON.ToJSON(item)) : ETag.Parse(item)).ToImmutableArray();
                    ETag.ValidatePair(tags, "ETags");
                    converted = CBORValue.FromArray(tags.Select(tag => toBinary ? tag.ToCBOR() : tag.ToTextCBOR()));
                }
                else if (ChildKind(kind, field) is { } childKind)
                    converted = converted.Kind == CBORValueKind.Array
                                    ? CBORValue.FromArray(converted.AsArray().Select(child => ConvertETagCBOR(child, childKind, toBinary)))
                                    : ConvertETagCBOR(converted, childKind, toBinary);
            }
            entries.Add(new(entry.Key, converted));
        }
        return CBORValue.FromMap(entries);
    }

    internal static Boolean IsMeasurement(String kind, String field)
        => kind switch
        {
            nameof(EVSE) => field is "maxVoltage" or "maxCurrent" or "maxPower" or "maxCapacity" or
                                       "maxVoltageRealTime" or "maxCurrentRealTime" or "maxPowerRealTime" or "maxCapacityRealTime",
            nameof(ChargingStation) or nameof(ChargingPool) => field is "maxVoltage" or "maxCurrent" or "maxPower" or "maxCapacity",
            nameof(GridConnectionPoint) => field is "nominalVoltage" or "nominalFrequency" or "contractedImportPower" or
                                                  "contractedExportPower" or "contractedImportApparentPower" or "contractedExportApparentPower",
            nameof(ChargingCable) => field is "length" or "resistance",
            nameof(ChargingProduct) => field is "minPower" or "maxPower" or "minEnergy" or "stopChargingAfterEnergy" or
                                               "minDuration" or "stopChargingAfterTime",
            nameof(ParkingProduct) => field is "minDuration" or "stopParkingAfterTime",
            nameof(ChargingTariffRestriction) => field is "minEnergy" or "maxEnergy" or "minPower" or "maxPower" or "minDuration" or "maxDuration",
            nameof(ChargingPriceComponent) => field == "stepSize",
            "GeoLocation" or nameof(AdditionalGeoLocation) => field is "alt" or "altitude",
            _ => false
        };

    /// <summary>
    /// The shares of an energy mix are [category, percentage] pairs, e.g. ["solar", "42.5 %"]:
    /// an array of them has its elements bound to the pair kind, whose second element is a reading.
    /// The environmental impacts are [category, amount] pairs, e.g. ["CarbonDioxide", "350 g/kWh"]
    /// (see WWCP_POI2's EnvironmentalImpactAmount): an amount per kWh, which Styx has no unit for,
    /// so they stay text.
    /// </summary>
    internal static String? PairKind(String kind)
        => kind is "EnergySource"
               ? kind + "Pair"
               : null;

    /// <summary>
    /// Whether the element at the given index of a pair is a reading.
    /// </summary>
    internal static Boolean IsPairReading(String kind, Int32 index)
        => kind is "EnergySourcePair" && index == 1;

    /// <summary>
    /// Visit the [category, percentage] pairs below the given document.
    /// </summary>
    internal static void VisitPairs(JObject json, String kind, Action<JArray, String> action)
        => Visit(json, kind, "", (document, type, path) => {
            foreach (var property in document.Properties())
                if (ChildKind(type, property.Name) is { } childKind && PairKind(childKind) is not null && property.Value is JArray pairs)
                    for (var index = 0; index < pairs.Count; index++)
                        if (pairs[index] is JArray { Count: 2 } pair)
                            action(pair, path + "/" + Escape(property.Name) + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });

    private static readonly HashSet<String> RuntimeEntityKinds = new(StringComparer.Ordinal) {
        nameof(RoamingNetwork), nameof(ChargingStationOperator), nameof(EMobilityProvider), nameof(ChargingPool),
        nameof(ChargingStation), nameof(EVSE), nameof(ChargingTariff), nameof(EnergyMeter), nameof(GridOperator),
        nameof(ParkingOperator), nameof(ParkingGarage), nameof(ParkingSpace), nameof(ParkingSensor), nameof(ParkingSpaceGroup),
        nameof(EVSEGroup), nameof(ChargingStationGroup), nameof(ChargingPoolGroup), nameof(ChargingTariffGroup)
    };

    private static readonly HashSet<String> TaggedKinds = new(RuntimeEntityKinds.Concat(new[] {
        nameof(ChargingConnector), nameof(ChargingCable), nameof(GridConnectionPoint), nameof(ChargingStationManufacturer),
        nameof(TransparencySoftware), nameof(InfrastructureEntityType.TransparencySoftwareCertificate), nameof(TransparencySoftwareStatus), nameof(Brand), nameof(EnergyMix),
        nameof(ChargingProduct), nameof(ParkingProduct), nameof(ChargingTariffElement), nameof(ChargingTariffRestriction),
        nameof(ChargingPriceComponent), nameof(Image), nameof(AdditionalGeoLocation), nameof(AuthenticationModes),
        nameof(PublicKey), nameof(ImmutableCryptoKeyInfo), nameof(RootCAInfo), nameof(EVRoamingPartnerInfo)
    }), StringComparer.Ordinal);

    private static readonly String[] RuntimeFields = [
        "status", "adminStatus", "statusSchedule", "adminStatusSchedule", "lastStatusUpdate",
        "maxVoltageRealTime", "maxCurrentRealTime", "maxPowerRealTime", "maxCapacityRealTime",
        "maxVoltagePrognoses", "maxCurrentPrognoses", "maxPowerPrognoses", "maxCapacityPrognoses",
        "energyMixRealTime", "energyMixPrognoses"
    ];

    internal static Boolean IsRuntimeProperty(String kind, String field)
        => RuntimeEntityKinds.Contains(kind) && RuntimeFields.Contains(field, StringComparer.Ordinal);

    internal static void NormalizeStaticTimestamps(JObject json, String kind)
        => Visit(json, kind, "", (document, type, _) => {
            IEnumerable<String> fields = type switch {
                nameof(TransparencySoftwareStatus) or nameof(InfrastructureEntityType.TransparencySoftwareCertificate) or nameof(RootCAInfo) or nameof(EVRoamingPartnerInfo) => ["notBefore", "notAfter"],
                nameof(ChargingTariffRestriction) => ["startDate", "endDate"],
                _ => RuntimeEntityKinds.Contains(type) ? ["created", "lastChange"] : []
            };
            foreach (var field in fields)
                if (InfrastructureJson.Date(document, field) is { } date)
                    document[field] = date.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        });

    internal static void RemoveRuntime(JObject json, String kind)
        => Visit(json, kind, "", (document, type, _) =>
        {
            if (RuntimeEntityKinds.Contains(type))
                foreach (var field in RuntimeFields) document.Remove(field);
            if (type == nameof(ImmutableCryptoKeyInfo)) document.Remove("privateKey");
        });

    internal static void RequireStatic(JObject json, String kind)
        => Visit(json, kind, "", (document, type, path) =>
        {
            foreach (var property in document.Properties())
                if (IsRuntimeProperty(type, property.Name))
                    throw new ArgumentException($"{path}/{property.Name}: runtime data is not allowed in a static ChangeSet. Use runtime updates instead.");
                else if (type == nameof(ImmutableCryptoKeyInfo) && property.Name == "privateKey")
                    throw new ArgumentException($"{path}/privateKey: private keys are not static POI content.");
        });

    private static void Prepare(JObject json, String kind, Boolean includeRuntime, Boolean includeVersionMetadata = false)
        => Visit(json, kind, "", (document, type, _) =>
        {
            document.Remove("ETags");
            document.Remove(POIContentProfile.PropertyName);
            if (!includeRuntime && RuntimeEntityKinds.Contains(type))
            {
                foreach (var field in RuntimeFields)
                    document.Remove(field);
            }
            if (!includeVersionMetadata && type == nameof(RoamingNetwork))
            {
                document.Remove("revision");
                document.Remove("appliedChangeSetId");
            }
        });

    internal static String? ChildKind(String kind, String field)
        => field switch
        {
            "chargingStationOperators" when kind == nameof(RoamingNetwork) => nameof(ChargingStationOperator),
            "gridOperators" when kind == nameof(RoamingNetwork) => nameof(GridOperator),
            "parkingOperators" when kind == nameof(RoamingNetwork) => nameof(ParkingOperator),
            "chargingStationManufacturers" when kind == nameof(RoamingNetwork) => nameof(ChargingStationManufacturer),
            "EVSEGroups" when kind == nameof(ChargingStationOperator) => nameof(EVSEGroup),
            "chargingStationGroups" when kind == nameof(ChargingStationOperator) => nameof(ChargingStationGroup),
            "chargingPoolGroups" when kind == nameof(ChargingStationOperator) => nameof(ChargingPoolGroup),
            "chargingTariffGroups" when kind == nameof(ChargingStationOperator) => nameof(ChargingTariffGroup),
            "parkingSpaces" when kind == nameof(ParkingOperator) => nameof(ParkingSpace),
            "parkingSensors" when kind == nameof(ParkingOperator) => nameof(ParkingSensor),
            "parkingSpaceGroups" when kind == nameof(ParkingOperator) => nameof(ParkingSpaceGroup),
            "eMobilityProviders" when kind == nameof(RoamingNetwork) => nameof(EMobilityProvider),
            "chargingPools" when kind is nameof(ChargingStationOperator) or nameof(ChargingPoolGroup) => nameof(ChargingPool),
            "chargingStations" when kind is nameof(ChargingPool) or nameof(ChargingStationGroup) => nameof(ChargingStation),
            "EVSEs" when kind is nameof(ChargingStation) or nameof(EVSEGroup) => nameof(EVSE),
            "socketOutlets" when kind == nameof(EVSE) => nameof(ChargingConnector),
            "chargingTariffs" when kind is nameof(ChargingStationOperator) or nameof(ChargingTariffGroup) => nameof(ChargingTariff),
            "parkingGarages" when kind == nameof(ParkingOperator) => nameof(ParkingGarage),
            "geometry" when kind is nameof(ParkingGarage) or nameof(ParkingSpace) or nameof(ParkingSensor) or nameof(ParkingSpaceGroup) => "GeoLocation",
            "energyMeters" when kind is nameof(ChargingPool) or nameof(ChargingStation) => nameof(EnergyMeter),
            "energyMeter" when kind is nameof(EVSE) or nameof(GridConnectionPoint) => nameof(EnergyMeter),
            "gridConnectionPoint" when kind == nameof(ChargingPool) => nameof(GridConnectionPoint),
            "transparencySoftware" when kind == nameof(EnergyMeter) => nameof(TransparencySoftwareStatus),
            "transparencySoftware" when kind == nameof(RoamingNetwork) => nameof(TransparencySoftware),
            "transparencySoftwareCertificates" when kind == nameof(RoamingNetwork) => nameof(InfrastructureEntityType.TransparencySoftwareCertificate),
            "parkingProducts" when kind == nameof(ParkingOperator) => nameof(ParkingProduct),
            "cable" when kind == nameof(ChargingConnector) => nameof(ChargingCable),
            "brand" or "brands" when RuntimeEntityKinds.Contains(kind) => nameof(Brand),
            "dataLicenses" when RuntimeEntityKinds.Contains(kind) || kind == nameof(Brand) => "DataLicense",
            "elements" when kind == nameof(ChargingTariff) => nameof(ChargingTariffElement),
            "priceComponents" when kind == nameof(ChargingTariffElement) => nameof(ChargingPriceComponent),
            "restrictions" when kind == nameof(ChargingTariffElement) => nameof(ChargingTariffRestriction),
            "energyMix" when RuntimeEntityKinds.Contains(kind) => nameof(EnergyMix),
            "energyMixPrognoses" when RuntimeEntityKinds.Contains(kind) => nameof(EnergyMixPrognosis),
            "periods" when kind == nameof(EnergyMixPrognosis) => nameof(EnergyMixPrognosisPeriod),
            "energySources" when kind is nameof(EnergyMix) or nameof(EnergyMixPrognosisPeriod) => "EnergySource",
            "environmentalImpacts" when kind is nameof(EnergyMix) or nameof(EnergyMixPrognosisPeriod) => "EnvironmentalImpact",
            "geoLocation" => "GeoLocation",
            "additionalGeoLocations" => nameof(AdditionalGeoLocation),
            "relatedLocations" => nameof(AdditionalGeoLocation),
            "mobilityRootCAs" => nameof(RootCAInfo),
            "evRoamingPartners" => nameof(EVRoamingPartnerInfo),
            "address" => "Address",
            "images" => nameof(Image),
            "authenticationModes" => nameof(AuthenticationModes),
            "cryptoKeys" when kind == nameof(ChargingStationManufacturer) => nameof(ImmutableCryptoKeyInfo),
            "publicKeys" when kind == nameof(EnergyMeter) => nameof(PublicKey),
            _ => null
        };

    internal static void Visit(JObject document, String kind, String path, Action<JObject, String, String> action, Boolean stablePaths = false)
    {
        action(document, kind, path);
        foreach (var property in document.Properties().ToArray())
        {
            var childKind = ChildKind(kind, property.Name);
            if (childKind is null) continue;
            var childPath = path + "/" + Escape(property.Name);
            if (property.Value is JObject child) Visit(child, childKind, childPath, action, stablePaths);
            if (property.Value is JArray children)
                for (var index = 0; index < children.Count; index++)
                    if (children[index] is JObject item)
                    {
                        var selector = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (stablePaths && Enum.TryParse<InfrastructureEntityType>(childKind, out var type) &&
                            InfrastructureChangeSchema.Relations.TryGetValue(type, out var relation) && relation.Parent.ToString() == kind &&
                            relation.Field == property.Name && item[InfrastructureChangeSchema.IdField(type)]?.Value<String>() is { } id)
                            selector = "@id=" + InfrastructureChangeSchema.Identity(type, id);
                        Visit(item, childKind, childPath + "/" + Escape(selector), action, stablePaths);
                    }
        }
    }

    private static String Escape(String text) => text.Replace("~", "~0").Replace("/", "~1");

    private static ImmutableDictionary<String, ImmutableArray<ETag>> ReadDeclarations(JObject json, String kind)
    {
        var declarations = ImmutableDictionary.CreateBuilder<String, ImmutableArray<ETag>>(StringComparer.Ordinal);
        Visit(json, kind, "", (document, _, path) =>
        {
            if (document[POIContentProfile.PropertyName] is { } profile)
                POIContentProfile.Require(profile.Type == JTokenType.String ? profile.Value<String>() : null);
            if (document["ETags"] is { } tags)
            {
                POIContentProfile.Require(document[POIContentProfile.PropertyName]?.Value<String>());
                declarations.Add(path, ReadTags(tags));
            }
        }, stablePaths: true);
        return declarations.ToImmutable();
    }

    private static ImmutableArray<ETag> ReadTags(JToken token)
    {
        if (token is not JArray array || array.Count != 2)
            throw new ArgumentException("ETags: expected the JSON and CBOR SHA-256 identifier arrays.");
        return ETag.ValidatePair(array.Select(ETag.Parse).ToImmutableArray(), "ETags");
    }

    internal static void RemoveETags(JObject json, String kind)
        => Visit(json, kind, "", (document, _, _) => {
            if (document[POIContentProfile.PropertyName] is { } profile)
                POIContentProfile.Require(profile.Type == JTokenType.String ? profile.Value<String>() : null);
            document.Remove("ETags");
            document.Remove(POIContentProfile.PropertyName);
        });

    /// <summary>
    /// Assign deterministic metadata defaults to nested POI nodes introduced by a ChangeSet.
    /// Existing timestamps and customer data remain content supplied by the caller.
    /// </summary>
    internal static void InitializeNestedMetadata(JObject json, String kind, DateTimeOffset timestamp)
        => Visit(json, kind, "", (document, type, path) =>
        {
            if (path.Length == 0 || !RuntimeEntityKinds.Contains(type)) return;
            var created = InfrastructureJson.Date(document, "created");
            var changed = InfrastructureJson.Date(document, "lastChange");
            document["created"] = (created ?? changed ?? timestamp).ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            document["lastChange"] = (changed ?? created ?? timestamp).ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        });

    internal static T WithoutETags<T>(Func<T> serialize)
    {
        untaggedSerializationDepth++;
        try { return serialize(); }
        finally { untaggedSerializationDepth--; }
    }

    private static void ValidateDeclarations(ImmutableDictionary<String, ImmutableArray<ETag>> declarations, JObject json, String kind)
    {
        var remaining = declarations.Keys.ToHashSet(StringComparer.Ordinal);
        Visit(json, kind, "", (document, type, path) =>
        {
            if (!declarations.TryGetValue(path, out var expected)) return;
            var content = (JObject) document.DeepClone();
            Prepare(content, type, false);
            if (!expected.SequenceEqual(Tags(content, type)))
                throw new ArgumentException($"{path}/ETags: content identifiers do not match the reconstructed POI content.");
            remaining.Remove(path);
        }, stablePaths: true);
        if (remaining.Count != 0)
            throw new ArgumentException("ETags: a declared POI node is missing after reconstruction.");
    }

    private static String Kind(IImmutablePOI value)
        => value is RoamingNetworkDataSnapshot ? nameof(RoamingNetwork) :
           value is AuthenticationModes ? nameof(AuthenticationModes) :
           value is ECCPublicKey ? nameof(PublicKey) : value.GetType().Name;

    private static String Kind(Type type)
        => type == typeof(RoamingNetworkDataSnapshot) ? nameof(RoamingNetwork) :
           typeof(AuthenticationModes).IsAssignableFrom(type) ? nameof(AuthenticationModes) :
           typeof(PublicKey).IsAssignableFrom(type) ? nameof(PublicKey) : type.Name;

    private static JObject Document(IImmutablePOI value, Boolean includeRuntime = false)
    {
        if (value is RoamingNetwork network)
        {
            var document = network.DataSnapshot.GetDocument();
            if (includeRuntime) network.WriteCurrentRuntimeStatuses(document);
            return document;
        }
        if (value is RoamingNetworkDataSnapshot snapshot) return snapshot.GetDocument();
        var retained = POISnapshotRepresentation.Get(value);
        if (retained is null) return WithoutETags(() => POIJSON.Document(value));
        if (includeRuntime)
            POISnapshotRepresentation.OverlayRuntime(retained, WithoutETags(() => POIJSON.Document(value)), Kind(value));
        return retained;
    }
}
