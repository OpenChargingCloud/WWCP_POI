# WWCP POI

[![CI](https://github.com/OpenChargingCloud/WWCP_POI/actions/workflows/ci.yml/badge.svg)](https://github.com/OpenChargingCloud/WWCP_POI/actions/workflows/ci.yml)
[![Nightly](https://github.com/OpenChargingCloud/WWCP_POI/actions/workflows/nightly.yml/badge.svg)](https://github.com/OpenChargingCloud/WWCP_POI/actions/workflows/nightly.yml)

WWCP/POI is the *"Git of EV charging related information sharing"*.

It provides a decentralized, cryptographically verifiable approach to synchronizing EV charging infrastructure information between different actors, including Charging Station Operators (CSOs/CPOs), E-Mobility Providers (EMPs), Grid Operators (GOs), roaming platforms, and ultimately EV drivers using their smartphones.

These datasets include physical infrastructure information, such as charging pools, charging stations, EVSEs, connectors and energy meters, as well as logical information, such as charging tariffs, grid connection points, cryptographic identities, trust anchors for legally relevant measurements and commercial offers.

Inspired by Git and Merkle-tree-based distributed systems, WWCP/POI introduces a fundamentally new approach to EV charging infrastructure information sharing, making it possible to answer several critical questions that traditional EV roaming protocols have left unresolved:

1. ***"Are the 10,000,000 charging stations on this server really identical to those on another server?"*** Traditional EV roaming protocols, such as OICP, OCHP and OCPI, largely follow a SQL database-oriented synchronization model: exchange objects, use (additional) identifiers and modification timestamps, and hope that every participant eventually arrives at the same state. WWCP/POI in contrast provides immutable snapshots and changesets and calculates a hirachical hash value of the entire roaming network. By this participants now can compare a single digest, instead of comparing millions of database records. If the hashes differ, the hierarchical structure helps to identify the affected subtrees. Missing commits and changesets can then be exchanged without retransmitting the entire network over and over again.

2. ***"Who is allowed to change charging infrastructure information, and can anyone verify it?"*** In conventional roaming architectures, a receiving platform must largely trust that its upstream data provider was authorized to publish or modify the information it forwarded. This becomes especially problematic with roaming hubs, aggregators and other intermediaries *(men-in-the-middle)*. Data may pass through several independent organizations before it reaches an EMP or an EV driver. Transport channel authentication like *Transport Layer Security (TLS)* alone does not establish who originally authorized a particular data modification. WWCP/POI therefore uses digitally signed changesets with explicit ownership rules.

3. ***"Is this charging station information and charging tariff authentic, up-to-date and still verifiable months later?"*** Today, EV drivers often have little reliable evidence that the charging station information and tariffs displayed by their navigation system or charging application genuinely originated from the responsible operator. Even worse, when a charging invoice arrives weeks later, how can a driver establish which tariff had actually been published when charging began? An EV driver normally wants to know only a few things: *"Is this the correct charging station? Does it support my vehicle? What will charging cost? Can I trust the information being presented to me?"* Therefore there is no reason for a smartphone to download millions of unrelated charging station records just to answer those few questions, but on the other hand a screenshot of the charging station display or app is hardly a satisfactory solution to **digital consumer protection**. WWCP/POI enables cryptographically verifiable chain of trust and hierarchical inclusion proofs before, during and after a charging session.

4. ***"Why Germany's digital metrology failed to deliver trustworthy measurement data?"*** The famous *German Calibration Law (Eichrecht)* is a well-known example how well-intentioned approaches fail in practice. Digital signatures on calibrated measurement data alone do not provide additional security, when the public keys to validate the measurements are sent along the measurement data, as every internal attacker can easily modify the measurements, replace the public keys and recalculate the signatures. WWCP/POI therefore also acts as *domain-specific public key infrastructure* providing trustworthy cryptographic anchors for validating metrological measurements.

5. ***Why are slowly changing infrastructure data and rapidly changing operational data still mixed together?*** Traditional EV roaming protocols like OICP, OCHP and OCPI often use substantially similar REST-based communication patterns for two fundamentally different categories of information: **Slowly changing data** includes charging station locations, connector types, installed hardware, infrastructure ownership, general charging tariffs and cryptographic trust anchors and therefore requires *reproducible consistency*. **Fast-changing data** includes EVSE availability, operational status, reservations, live energy information and dynamic tariffs and therefore requires *low latency*. These categories have different requirements for caching, synchronization, consistency, latency and historical retention and should not be forced into the same synchronization model with the poor result that most dynamic status and tariff information today is often much older than the exspected 1 minute dead-line defined by the *Alternative Fuels Infrastructure Regulation (AFIR)*. WWCP/POI builds upon the EVQI overlay communication protocol stack allowing to use HTTP/1.1 WebSockets and multiple concurrent data streams of HTTP/2 and HTTP/3.

7. ***"How can we enable future use cases and services without breaking compatibility with older hard- and software?"*** One major design flaw of traditional EV charging protocols are overly strict message schema restrictions and ignoring that true *interoperability* also means to be interoperable with their past and future protocol versions. WWCP/POI makes *vendor extensions* a first-class use case allowing everyone to extend messages and data structures in a controlled way. For serialization WWCP/POI uses canonical JSON and CBOR with metrological and linked data extensions.

8. ***"Can existing EV roaming systems benefit without being fully replaced?"*** WWCP/POI as a *GNU-inspired* Open Source project is not intended to require the immediate replacement of OICP, OCHP, OCPI or the European DATEX II ecosystem. Existing systems can import data into the WWCP/POI domain model or expose synchronized information through established interfaces, including OCPI and DATEX II. WWCP/POI enables practical uses beyond conventional roaming, such as independently verifiable AFIR open-data publications, historical infrastructure audits, synchronization diagnostics and consumer-facing tariff transparency.

9. ***"Is WWCP/POI yet-another-centralized-infrastructure?"*** Just like within Git there is no leader: every server commits; the history is a graph of commits, and tips that do not conflict are merged deterministically, so that all servers make the same merge commits. And there is no root private key either: every operator signs its own data with its own keys, and the roaming network operator may be a quorum of key holders, e.g. 2 of 3 companies. Then everything it signs, its key statement included, needs enough signatures to reach the defined and signed quorum. No single company decides for the entire roaming network.


## The Domain Model

```mermaid
flowchart TD
    RoamingNetwork --> ChargingStationOperator
    RoamingNetwork --> ChargingStationManufacturer
    ChargingStationManufacturer --> ChargingStationModel
    RoamingNetwork --> EMobilityProvider
    RoamingNetwork --> GridOperator
    RoamingNetwork --> ParkingOperator
    RoamingNetwork --> TransparencySoftwareManufacturer
    TransparencySoftwareManufacturer --> TransparencySoftware
    RoamingNetwork --> ConformityAssessmentBody
    ConformityAssessmentBody --> ConformityCertificate
    RoamingNetwork --> CalibrationLaboratory
    RoamingNetwork --> EnergyMeterManufacturer
    EnergyMeterManufacturer --> EnergyMeterModel
    ParkingOperator --> ParkingGarage
    ParkingOperator --> ParkingSpace
    ParkingOperator --> ParkingSensor
    ParkingOperator --> ParkingTemplatesGroups["ParkingSpaceTemplate,<br/>ParkingSpaceGroup"]
    ParkingOperator --> ParkingProduct
    ChargingStationOperator --> ChargingTariff
    ChargingStationOperator --> Templates["EVSETemplate, ChargingStationTemplate,<br/>ChargingPoolTemplate, ChargingTariffTemplate"]
    ChargingStationOperator --> Groups["EVSEGroup, ChargingStationGroup,<br/>ChargingPoolGroup"]
    ChargingStationOperator --> ChargingTariffGroup
    ChargingStationOperator --> ChargingTariffOffer
    ChargingStationOperator --> MeterTemplatesGroups["EnergyMeterTemplate,<br/>EnergyMeterGroup"]
    GridOperator --> MeterTemplatesGroups
    EMobilityProvider --> Groups
    EMobilityProvider --> ChargingTariffOffer
    ChargingStationOperator --> ChargingPool
    ChargingStationOperator --> Brand
    ChargingPool --> Brand
    ChargingStation --> Brand
    EVSE --> Brand
    ChargingPool --> ChargingStation
    GridOperator --> GridConnectionPoint
    ChargingStation --> EVSE
    EVSE --> ChargingConnector
    ChargingPool --> EnergyMeter
    GridConnectionPoint --> EnergyMeter
    ChargingStation --> EnergyMeter
    EVSE --> EnergyMeter
    ChargingStation -. manufacturerId, modelId .-> ChargingStationModel
    ChargingPool -. gridConnectionPointId .-> GridConnectionPoint
    GridConnectionPoint -. maintainedBy .-> ChargingStationOperator
    ParkingSpace -. parkingGarageId .-> ParkingGarage
    ParkingSpace -. parkingSensorIds .-> ParkingSensor
    ParkingGarage -. chargingStationIds .-> ChargingStation
    ParkingSpace -. parkingProductIds .-> ParkingProduct
    ChargingStation -. parkingSpaceIds .-> ParkingSpace
    EVSE -. chargingTariffIds .-> ChargingTariff
    EVSE -. templateIds .-> Templates
    ChargingTariffOffer -. groupIds .-> Groups
    EnergyMeter -. manufacturerId, modelId .-> EnergyMeterModel
    ChargingStation -. certificateIds .-> ConformityCertificate
    EnergyMeter -. certificateIds .-> ConformityCertificate
    ConformityCertificate -. manufacturer, model, revisions, firmware .-> ChargingStationModel
    ConformityCertificate -. manufacturer, model, revisions, firmware .-> EnergyMeterModel
    EnergyMeter -. transparencySoftwareStatus .-> TransparencySoftware
    ConformityCertificate -. verified/compatible .-> TransparencySoftware
    RoamingNetwork -. dataLicenses .-> DataLicense
    ChargingStationOperator -. dataLicenses .-> DataLicense
    ChargingPool -. dataLicenses .-> DataLicense
```

Solid lines embed completely (`chargingStationOperators`, `chargingStationManufacturers`, `chargingStationModels`, `eMobilityProviders`,
`gridOperators`, `parkingOperators`, `energyMeterManufacturers`, `energyMeterModels`, `transparencySoftwareManufacturers`, `transparencySoftware`, `conformityAssessmentBodies`, `certificates`, `calibrationLaboratories`, `chargingTariffs`,
`EVSETemplates`, `chargingStationTemplates`, `chargingPoolTemplates`, `chargingTariffTemplates`, `energyMeterTemplates`,
`EVSEGroups`, `chargingStationGroups`, `chargingPoolGroups`, `chargingTariffGroups`, `energyMeterGroups`, `chargingTariffOffers`,
`chargingPools`, `chargingStations`, `EVSEs`, `chargingConnectors`, `energyMeters`, `gridConnectionPoints`, `parkingGarages`,
`parkingSpaces`, `parkingSensors`, `parkingSpaceTemplates`, `parkingSpaceGroups`, `parkingProducts`, `brands`), each 0..n
in the order of their ids; a grid connection point and an EVSE each have 0..1 `energyMeter`.
Dotted lines are references, which must exist in the network.
A pool, station, EVSE, tariff or template belongs to the operator its id names; ids are unique within the operator.
Groups and charging tariff offers belong to the party embedding them, a group's id naming that party; their ids are
unique within the network, as those of energy meter templates and groups, of a charging station operator or of a grid operator.
Energy meter, grid connection point, parking garage, space, sensor, space template, space group and product ids are unique within the network;
parking product ids compare case-sensitively.

- **Content:** everything in the JSON and CBOR representations, completely, in a fixed order:
  children and licenses embedded, `created`, `lastChange` and `customData` included,
  timestamps to the millisecond. CBOR uses the keys and values of JSON.
- **Charging pool:** `address`, `geoLocation`, `timeZone` (e.g. `Europe/Berlin`), `parkingType`, `accessibility`,
  `entranceAddress`/`entranceLocation`, `exitAddress`/`exitLocation`, `arrivalInstructions`, `chargingWhenClosed`,
  `facilities`, `paymentOptions`, `uiFeatures`, `features` and `parkingRestrictions` (sets of names, in their order),
  `locationLanguages` (in their given order), `relatedLocations` (`{geoLocation, name?}`, in their given order) and
  `authenticationModes` (`{type, cardTypes?, brands?, number?, stationCode?, channels?}` with the types of WWCP,
  e.g. `RFID`, `CreditCard`, `SMS`, `SecureDynamicQRCode`; a type only once, in the order of the types). RFID may
  name card types and embed the brands whose cards it takes; SMS and PhoneCall need their `number`;
  SecureDynamicQRCode its `channels` (`BLE`, `Display`, `NFC`), which a pool naming the payment option `EVTaler`
  needs. Their accessibility, as the OCPI
  Accessibility Extension: `services` (e.g. `ACCESSIBLE_CHARGING`, `ASSISTANCE`) and `standards` (e.g.
  `PAS 1899:2022`), sets of names, and `assistanceServiceDetails`. The NUTS regions it is in: `nutsCodes`, e.g. `DEG`.
- **Web payment page:** `webPaymentURL` of a charging station operator, a pool and a station (and of their templates):
  where an EV driver pays ad hoc and starts, the station's own before its pool's before its operator's - not the URL
  in the dynamic QR code of a station, which is of one EVSE and changes every few minutes; signed by a key that may
  sign `payments`, as whoever changes it redirects payments
  ([Web payment page](docs/ChargingStationOperator.md#web-payment-page)).
- **Charging station:** `address` and `geoLocation` when they differ from its pool's, `accessibility`, `vehicleTypes`,
  `euVehicleCategories` (e.g. `M1`) and `features` (sets of names), `calibrationInfo`/`certificationInfo` (URLs), `maxPower` (W) it delivers at once, at most that of its EVSEs together,
  `manufacturerId`/`modelId`, a model of its manufacturer, its `hardwareRevision` and `firmwareVersion`, one of the
  model's each, and the `parkingSpaceIds` of the network it charges at.
- **EVSE:** `currentTypes`, `chargingModes` (arrays of names), `maxVoltage` (V), `maxCurrent` (A),
  `maxPower` (W), `geoLocation` when it differs from its station's, `maxReservationDuration` (s),
  `physicalReference` and `chargingConnectors` (`{@id, type, lockable?, format?, cableLength?, cableWeight?,
  cableManagementSystem?, standards?, images?}`, `format` `SOCKET` or `CABLE`, a cable in m and kg, none for a
  socket). Their accessibility: `reachDistance` (m), `operationTimeout` (s), `extendedOperationTimeout` and
  `standards`.
- **Grid connection point:** a description without status, embedded in its grid operator; pools name it by
  `gridConnectionPointId`: `voltageLevel`, `connectionType`,
  `nominalVoltage` (V), `nominalFrequency` (Hz), `contractedImport/ExportPower` (W),
  `contractedImport/ExportApparentPower` (VA), `connectionAgreementId`, `networkLocationId`,
  `marketLocationIds`, `meteringLocationIds`, and `maintainedBy` (`{entityType, entityId}`, a charging station
  operator or parking operator; absent: the grid operator). Missing values are unknown; active power must not
  exceed apparent power.
- **Energy meter:** `role` (e.g. `grid`, `pv`, `battery`), `manufacturerId`, `modelId`, `modelURL`,
  `serialNumber`, `hardwareRevision`, `firmwareVersion`; with admin status and status. How it signs its
  measurements, `signatureMethods` (predefined the formats Chargy verifies, e.g. `OCMF`, `EDL40`), and the
  `publicKeys` it signs them with: `{@id, key, certificateChain?}`, the DER encoded SubjectPublicKeyInfo as Base64,
  identified by its SHA-256, of any curve, e.g. secp192r1 as well, with the certificates of the key.
  Its manufacturer is an energy meter manufacturer of the network, its `modelId` one of its models, its
  `hardwareRevision` and `firmwareVersion` one of the model's each.
- **Manufacturers and models:** charging station and energy meter manufacturers are parties, as the operators are:
  added and removed by the RNO with their keys, they state their models themselves, with a key that may sign
  `models`. A model (`ChargingStationModel`, `EnergyMeterModel`) is unique within its manufacturer only, so every change
  of it names its manufacturer as its parent; it names its `hardwareRevisions` and `firmwareVersions`, a product page
  and datasheet, images and its ratings: of a charging station model `maxPower`, `currentTypes`, `connectorTypes` and
  `numberOfEVSEs`, of an energy meter model `currentTypes`, `maxCurrent`, `accuracyClass`, `measurands` and
  `signatureMethods`. A station, a meter or a template names a model only with its manufacturer, and only one of it,
  a hardware revision and a firmware version only with the model, and only one of it.
- **Parking:** a parking operator owns its garages, spaces and sensors directly. A space may name a
  `parkingGarageId` and `parkingSensorIds` of the same operator, and who (`parkingRestrictions`, e.g. `DISABLED`) and which
  vehicles (`euVehicleCategories`) may park there; garages, spaces and sensors may name
  `chargingStationIds` of the network. All have admin status and status. Parking products (`minDuration`,
  `stopParkingAfterTime` in s, without status and timestamps) are named by `parkingProductIds` of garages,
  spaces and space templates of the same operator; they offer, they do not calculate prices. A space also tells what an
  OCPI 2.3 `Parking` does: `vehicleTypes`, maximum vehicle measures (kg, m), its `length`/`width`, `evsePosition`,
  `direction`, `surface`, `slope`, `timeLimit`, `roofed`, `illuminated` and further flags, `standards` and `images`.
  Where no parking operator defines the spaces of a charging station, its charging station operator can, as
  `parkingSpaces` of its own.
- **Charging tariff:** as in OCPI: `currency` (ISO 4217), `tariffType` (`AD_HOC_PAYMENT`, `PROFILE_CHEAP`,
  `PROFILE_FAST`, `PROFILE_GREEN`, `REGULAR`), `tariffURL`, `minPrice`/`maxPrice` (`{excludingVAT, includingVAT?}`),
  `paymentMeans` (e.g. `CREDIT_CARD`, `QR_CODE`) and `paymentBrands` (e.g. `VISA`), sets of names, `validFrom`/`validUntil`
  (timestamps) and `elements`, each with
  `priceComponents` (`{type, price, vat?, stepSize}`, `type` one of `ENERGY`, `FLAT`, `MAX_CURRENT`,
  `MIN_CURRENT`, `PARKING_TIME`, `TIME`; `stepSize` in Wh, A or s, positive, for every type but `FLAT`,
  which has none) and optional `restrictions` (`startTime`/`endTime` as `HH:mm`, `startDate`/`endDate` as `yyyy-MM-dd`, `min/maxEnergy` (Wh),
  `min/maxCurrent` (A), `min/maxPower` (W), `min/maxDuration` (s), `daysOfWeek`, `reservation`). EVSEs name
  `chargingTariffIds` of their operator.
- **Brands:** `brands` (`{@id, name, description?, logo?, homepage?, customData?}`, without status and timestamps),
  embedded completely in what they are a brand of, meaning something of their own on every level: a charging station
  operator is a white-label solution for them, a charging pool, station or EVSE also appears under them, an RFID
  authentication mode takes their cards. The levels are never mixed, and the network has no registry of brands;
  see [docs/Brand.md](docs/Brand.md).
- **Opening times:** `openingTimes` of charging pools, charging stations and parking garages, as Styx's
  `OpeningTimes` write them: `24/7`, `regularOpenings` (`[{ "monday": [{ "begin": "07:00", "end": "21:00" }] }]`),
  `exceptionalOpenings`/`exceptionalClosings` (`["begin -> end"]`), `freeText`. Without regular openings it is 24/7.
- **Energy mix:** `energyMix` of charging pools and charging tariffs: `energySources` and `environmentalImpacts`
  (`[]` means unknown), `supplierName`, `productName`, `additionalRemarks`.
- **Images:** `images` of charging pools, stations, EVSEs and parking garages, in their given order:
  `url`, `category` (e.g. `LOCATION`, `CHARGER`), `type`, `width`, `height`, `thumbnail`; a URL only once.
- **Templates:** EVSEs, charging stations, charging pools, charging tariffs, parking spaces and energy meters name
  templates of their owner in `templateIds`, in an order of their own, the first deciding: EVSE, charging station,
  charging pool and charging tariff templates of their charging station operator, parking space templates of their
  parking operator, energy meter templates of a charging station operator or, of a grid connection point, of its grid
  operator. A template gives any property of its members but their identification, name, description, what they embed
  and their energy meters, e.g. the connectors of all EVSEs of a type, the model and the hotline of all stations of a
  model, the payment options of all pools of a site partner, the currency of many tariffs, the dimensions and the roof
  of all parking spaces of a level, the manufacturer, model and firmware of a series of energy meters, given once; EVSE,
  charging station and charging pool templates also a `chargingTariffId` for the EVSEs. Templates have no status.
- **Effective members:** the members take what their templates give at runtime:
  `chargingStationOperator.EffectiveChargingPools`, with their effective stations and EVSEs,
  `TryGetEffectiveEVSE(id, out var evse)` and alike; the effective members embed the effective energy meters, and so
  do the effective grid connection points of a grid operator. A single value is the member's own, else the one of the
  first of its templates giving one; arrays are united. POI_API serves and searches them, with the ETag a precondition
  names as `X-Stored-ETag`, the OCPI and DATEX II publishers publish them, their importers keep in the templates what
  they give; the network, its ETags and change sets keep the properties where they are given. See
  [docs/](docs/README.md#templates-and-effective-members).
- **Groups:** EVSE, charging station, charging pool and charging tariff groups name members (`EVSEIds`,
  `chargingStationIds`, `chargingPoolIds`, `chargingTariffIds`): of their charging station operator, or, the first
  three, of an e-mobility provider, members of any operator by weak references. Parking space groups name
  `parkingSpaceIds`; energy meter groups name `energyMeterIds`, of a charging station operator those of its pools,
  stations and EVSEs, of a grid operator those of its grid connection points. Groups may overlap, give their members
  nothing, and have admin status and status.
- **Charging tariff offers:** another price for a time at the EVSEs of groups or of operators, of a charging station
  operator for its own EVSEs, or of an e-mobility provider for its customers at the EVSEs of any operator: a
  `chargingTariff` of its own or a `discount`, `notBefore`/`notAfter`, `openingTimes`, and for which sessions; two
  offers of one owner must not overlap. They change no member. See [docs/ChargingTariffOffer.md](docs/ChargingTariffOffer.md).
- **Transparency software:** releases (`TransparencySoftware`, one per version) are embedded in their
  manufacturer (`TransparencySoftwareManufacturer`, a party: it signs its releases itself, with a key that may sign
  `software`, and names what the EU Cyber Resilience Act asks of it: its role, a contact for vulnerabilities, its
  disclosure policy and its security advisories; a release names the end of its support period, its declaration of
  conformity and its bill of materials), their identifications unique within the network; certificates are embedded in
  the conformity assessment body that issued them (`ConformityAssessmentBody`, a party as well, which signs them with a
  key that may sign `certificates`, or the RNO in its place while it has no keys; the RNO names its
  `notifiedBodyNumber`, one body's only, and the legislations it is `notifiedFor`, e.g. `MID` or `CRA`, and a
  certificate's `legislation` must be one of them). A release keeps the version it was added with.
  Releases and certificates have no status and timestamps. A certificate (`ConformityCertificate`) is for a model of
  charging stations or of energy meters, with its manufacturer, in the hardware revisions and firmware versions of the
  model it covers, and names its components: the releases it verifies or finds compatible, and, of a charging station
  model, the energy meters it was issued with. A charging station and an energy meter name the certificates of their
  model in `certificateIds`, each covering their revision and firmware; every meter of a station is one of the energy
  meters a certificate of the station names, where it names any. An energy meter's `transparencySoftwareStatus`
  assigns releases with their `legalStatus`, at most one entry per release, and names no certificate: a certificate of
  the meter or of its station naming the release proves it.
- **ETags:** SHA-256, SHA-384 or SHA-512 over canonical JSON or canonical CBOR.
  They identify a version; `CalcETags()` and `ValidateETags(…)`. Every other entity has the ETags of its content as
  its parent embeds it, `ContentETag(format, algorithm)`, calculated once per entity: the HTTP `ETag` of POI_API and
  the one a precondition names. `ToJSON(IncludeETags: true)` and `ToCBOR(IncludeETags: true)` write them, in Base64
  unless asked otherwise, and reading checks them. Which bytes are hashed and signed is specified, with examples, in
  [SPECIFICATION.md](SPECIFICATION.md).
- **Runtime:** admin status and status are not content and have no ETags. Each entity keeps them
  typed in its status schedules (history and planned status), shared by all its versions:
  a change set takes them along, with the internal data. New entities are operational and
  available since their creation.
- **Energy status:** EVSEs and charging stations also have an energy status, `{used, available, storedEnergy?}`
  in W, W and Wh, for EVSEs also `currentVoltage?` in V and `remainingChargingTime?` in s, kept the same way;
  there is none until one is reported. Its schedule keeps the last ten.
- **Price status:** charging pools, charging stations and EVSEs also have a price status, `{prices: [{chargingTariffId,
  elements}, …]}`: new prices of charging tariffs of their operator at runtime, e.g. ad hoc prices following the
  electricity market, without a commit, kept the same way. For every tariff, the most specific one applies at an EVSE:
  its own before its station's before its pool's (`ChargingPrices.Effective`).
- **Keys:** the roaming network operator (RNO, the `operator` a roaming network embeds: the network
  has no keys of its own), charging station operators, e-mobility providers,
  grid operators and parking operators each name 1..n `signingKeys` (a grid operator not taking part none at all), short keys signing their change sets
  (e.g. secp256r1), and 1..n `identityKeys`, long-term keys signing changes of their identity keys (e.g. secp521r1):
  `{@id, key, notBefore?, notAfter?}`, the public COSE key as Base64 of its deterministic CBOR, identified by its
  SHA-256 COSE key thumbprint [RFC 9679] in lowercase hex. A key is not both.

### Entities

Every entity derives from `AImmutableEMobilityEntity`: an identification, a name, a description, a data source,
timestamps and custom data as content, and an admin status and a status as runtime status, shared by all its
versions. [docs/](docs/README.md) explains this base class and documents every entity with all the properties
a change set can manage:

| Entity | Description |
|---|---|
| [RoamingNetwork](docs/RoamingNetwork.md) | The root: one version of a roaming network with everything it embeds and its ETags. |
| [RoamingNetworkOperator](docs/RoamingNetworkOperator.md) | Its operator, the RNO, with the keys of the network; one may operate many networks. |
| [ChargingStationOperator](docs/ChargingStationOperator.md) | A charge point operator with its charging pools, tariffs, templates, groups and offers. |
| [ChargingPool](docs/ChargingPool.md) | A charging location: address, opening times, facilities, grid connection point and charging stations. |
| [ChargingStation](docs/ChargingStation.md) | A charger with its EVSEs, manufacturer and model, energy meters and energy status. |
| [EVSE](docs/EVSE.md) | One charging point: power, voltage, current, connectors, tariffs and energy status. |
| [ChargingTariff](docs/ChargingTariff.md) | A price as in OCPI: currency, elements with price components and restrictions. |
| [EVSETemplate](docs/EVSETemplate.md) | What the EVSEs naming it share, e.g. connectors and power, and a tariff for them. |
| [ChargingStationTemplate](docs/ChargingStationTemplate.md) | What the charging stations naming it share, e.g. model and hotline. |
| [ChargingPoolTemplate](docs/ChargingPoolTemplate.md) | What the charging pools naming it share, e.g. hotline and facilities. |
| [ChargingTariffTemplate](docs/ChargingTariffTemplate.md) | What the charging tariffs naming it share, e.g. currency and payment means. |
| [EVSEGroup](docs/EVSEGroup.md) | EVSEs of one operator, or of any operator for an e-mobility provider; a collection. |
| [ChargingStationGroup](docs/ChargingStationGroup.md) | Charging stations of one operator, or of any operator for an e-mobility provider; a collection. |
| [ChargingPoolGroup](docs/ChargingPoolGroup.md) | Charging pools of one operator, or of any operator for an e-mobility provider; a collection. |
| [ChargingTariffGroup](docs/ChargingTariffGroup.md) | Charging tariffs of one operator; a collection. |
| [ChargingTariffOffer](docs/ChargingTariffOffer.md) | Another price for a time at the EVSEs of groups or of operators, of an operator or an e-mobility provider. |
| [EnergyMeter](docs/EnergyMeter.md) | A meter of a pool, grid connection point, station or EVSE, with its transparency software and the certificates of its model. |
| [EnergyMeterTemplate](docs/EnergyMeterTemplate.md) | What a series of energy meters naming it shares, e.g. manufacturer, model and firmware. |
| [EnergyMeterGroup](docs/EnergyMeterGroup.md) | Energy meters of one charging station operator or grid operator; a collection. |
| [ChargingStationManufacturer](docs/ChargingStationManufacturer.md) | A maker of charging stations, a party with its models, which stations and certificates name. |
| [EMobilityProvider](docs/EMobilityProvider.md) | An e-mobility service provider with its keys, groups and offers. |
| [GridOperator](docs/GridOperator.md) | A distribution system operator with its grid connection points, each signed by its maintainer. |
| [ParkingOperator](docs/ParkingOperator.md) | Runs parking garages, spaces and sensors and offers parking products. |
| [ParkingGarage](docs/ParkingGarage.md) | A car park with opening times, images and parking products. |
| [ParkingSpace](docs/ParkingSpace.md) | One parking space, possibly in a garage, with its sensors and charging stations. |
| [ParkingSensor](docs/ParkingSensor.md) | A sensor detecting whether parking spaces are occupied, named by the spaces it watches. |
| [ParkingSpaceTemplate](docs/ParkingSpaceTemplate.md) | What the parking spaces naming it share, e.g. garage, dimensions and roof. |
| [ParkingSpaceGroup](docs/ParkingSpaceGroup.md) | Parking spaces of one operator, e.g. a level or a zone; a collection. |

## Change sets

A change set is an ordered list of changes against one version, named by its before ETags,
leading to the version named by its after ETags.

```csharp
var rno = new RoamingNetworkOperator(
              RoamingNetworkOperator_Id.Parse("GraphDefined"),
              IdentityKeys:            [ POIPublicKey.From(rnoIdentityKey) ],  // e.g. secp521r1
              SigningKeyCertificates:  [ RoamingNetworkSigningKeyCertificate.Create(       // its signing keys, each
                                             rnoIdentityKey, COSEAlgorithm.ES512,           // certified by its holder
                                             RoamingNetworkOperator_Id.Parse("GraphDefined"),
                                             POIPublicKey.From(rnoSigningKey),              // e.g. secp256r1
                                             Timestamp.Now) ]
          );

var gef = new ChargingStationOperator(
              ChargingStationOperator_Id.Parse("DE*GEF"),
              I18NString.Create(Languages.en, "GraphDefined"),
              IdentityKeys:  [ POIPublicKey.From(gefIdentityKey) ],  // e.g. secp521r1
              SigningKeys:   [ POIPublicKey.From(gefSigningKey)  ]   // e.g. secp256r1
          );

var qa1 = new RoamingNetwork(
              RoamingNetwork_Id.Parse("QA"),
              DataSource:                "Quality Assurance",
              Operator:                  rno,
              ChargingStationOperators:  [ gef ]
          );

var cs1 = qa1.CreateChangeSet(
              [
                  RoamingNetworkChange.UpdateProperty(gef, "telephone",  null, "+49 555 12345678")
              ])
              Sign(gefSigningKey, POIPublicKey.From(gefSigningKey).Id, COSEAlgorithm.ES256).
              Sign(rnoSigningKey, POIPublicKey.From(rnoSigningKey).Id, COSEAlgorithm.ES256)
          );

var rn2 = qa1.ApplyChangeSet(cs1);   // qa1 stays as it was!
```

- **Identification:** the `@id` of a change set is the SHA-256 of its canonical JSON with its context, without `@id`
  and signatures (`cs.ContentId`, set by `CreateChangeSet` and `TryRebase`): the same content, the same change set.
  One identified otherwise, naming change sets in `rebasedFrom` it was not rebased from, or without changes is refused
  when read or committed (`cs.IdentificationError()`), so nobody commits another change set in place of one, e.g. one
  waiting for signatures; only the change set of a merge is identified by its parents (SPECIFICATION.md, section 4).
- **Changes:** `UpdateProperty`/`RemoveProperty` of every entity's own properties, not of its children;
  `Add`/`Remove` of operators, charging station and energy meter manufacturers and their models (`Add(model, manufacturerId)`),
  e-mobility providers, grid operators, parking operators,
  transparency software manufacturers and their releases (`Add(release, manufacturerId)`), conformity assessment bodies and
  their certificates (`Add(certificate, bodyId)`), pools, tariffs, templates, groups, offers, stations
  (`Add(station, poolId)`), EVSEs (`Add(evse, stationId)`), parking garages, spaces, sensors, space templates and space groups
  (`Add(space, parkingOperatorId)`) and grid connection points (`Add(point, gridOperatorId)`). Energy meters
  are properties of what embeds them (`energyMeters`, `energyMeter`).
  Every reference must exist; a referenced entity can not be removed. The members of an operator's groups, the
  groups of its offers and the references into the network are checked after the last change of a change set, so a
  charging station moved to another pool (`Remove` and `Add`) stays in its groups. The overload by the entity's
  type names it: a change is data, `{entityType, entityId, propertyName, oldValue, newValue}`, applied
  to the entity with that id in the version it is applied to.
- **Old values:** `CreateChangeSet` gives every change the value it finds, where it is given none; JSON `null` means
  "expected absent". A change finding another value conflicts. Values are compared as their content, their
  canonical JSON: the integer `22000` is the decimal `22000` the model holds, as a change set read from text says
  it, and `22000.0` is another value.
- **New values:** what a change set gives is what the content holds (SPECIFICATION.md section 4, `TryHeldAsGiven`):
  every changed entity is read again, and a new value it writes otherwise - an embedded object with its `@context`,
  identifications in another order or case, a country as `de`, a timestamp in another form - is refused.
  `CreateChangeSet` and merges write every new value as it is held before it is signed; one the content does not hold
  at all, e.g. `[]` where it holds none, is refused there as well (it is a `RemoveProperty`).
- **Preconditions:** a change set may name the ETags entities must still have, e.g. the HTTP `ETag` a client
  read a charging pool with: `CreateChangeSet(changes, Preconditions: [ version.Precondition("ChargingPool",
  poolId) ])`. It applies, is rebased and merged only while they hold: a change set made for an older version is
  refused when the head changed such an entity since, and tips conflict where the other one did;
  `TryGetEntityETag(entityType, entityId, …)` tells the ETag of an entity, as POI_API serves it with `?view=stored`.
- **Element changes:** `AddElement`, `RemoveElement`, `ReplaceElement`, `UpdateElementProperty` and
  `RemoveElementProperty` change one element of a property, named by an element path, e.g. a member of a group,
  `[{"propertyName": "EVSEIds", "elementId": "DE*GEF*E1*2"}]`, a brand of a pool,
  `[{"propertyName": "brands", "elementId": "blue-charge"}]`, or a property of a connector,
  `[{"propertyName": "chargingConnectors", "elementId": "1"}]` with `propertyName: "lockable"`. Elements of an array
  are named by their `@id`, texts by themselves; other arrays, e.g. the `elements` of a tariff, and the keys of a
  party are changed as a whole. An element change is checked as a change of the property it is part of, but its old
  value is the element: concurrent changes of other elements do not conflict. Merges, and so the differences the
  importers commit, write changes element by element (`POIElements.Diff`). See
  [docs/](docs/README.md#element-changes).
- **Timestamps:** a change set sets `lastChange` to its `CreatedAt`, so its after ETags are deterministic:
  of the roaming network always, of an entity when it is added or its own properties change, and of everything
  embedding an entity added, changed or removed, up to the roaming network: the `lastChange` of an entity tells
  the last change of its representation, as its ETag does; the history tells what changed.
- **Owners:** every change set must be signed by the owner of every change it makes, with a key the owner has
  in the version it is applied to, valid at its `createdAt` (`TryCheckOwnership`); every signature must be one of
  a key of a party. Nobody else's signature counts, there is no external trust configuration.
  - The **RNO** owns itself and the roaming network itself, and adds and removes parties, also charging station and
    energy meter manufacturers, which own their models, transparency software manufacturers, which own their
    releases, and conformity assessment bodies, which own their certificates: with their keys (a grid operator or a conformity assessment body not taking part
    without, then the RNO signs in its place until it gives it keys), each of their identity keys signing the change
    set as well, as the proof that the party holds it and asks to be added, without their children:
    `RoamingNetworkChange.Add(party)` leaves them out, `AddChildren(party)` gives the changes the party then
    signs to add them. The RNO decides
    who is a member: removing a party removes all its data with it, without the party's signature; the history
    keeps the versions before.
  - A **charging station operator** owns its properties, brands, pools, stations, EVSEs, tariffs, templates, groups
    and offers, and the brands embedded in them; a **parking operator** its parking data; an **e-mobility provider**
    its properties, groups and offers, which name data of others without changing it; grid operators their
    properties, energy meter templates and groups.
  - A **grid connection point** is owned by its maintainer: its grid operator, or the charging station operator
    or parking operator its `maintainedBy` names, e.g. while the grid operator does not take part. The grid
    operator takes it over or hands it on by changing `maintainedBy`; the maintainer can hand it on; an identity
    key of the RNO reassigns it.
  - Data is signed with a signing key. The `signingKeys` of a party are rotated with one of its current signing
    keys or, when none of them can sign any more, one of its identity keys; its `identityKeys` only with one of
    its identity keys. For recovery, an identity key of the RNO changes both kinds of keys of every other party.
    A party keeps at least one key of each kind.
  - The RNO's identity keys are the root of trust: nobody can replace them once they are lost or expired.
    An RNO should therefore name at least two identity keys with different `notAfter`, one of them kept
    offline, and replace an identity key well before it expires. The RNO is neither added nor removed: it comes
    with the network, and a network without one can not be changed where only the RNO may.
  - **Quorum:** several holders, e.g. companies, may share the keys of the RNO, each key naming its `holder`, and
    the RNO its `minConsensus`, more than half of the holders of each kind of keys: then everything it signs needs
    keys of `minConsensus` different holders, its key statement included, and an app needs attestations of as many.
    Holders are counted, not keys ([docs/RoamingNetworkOperator.md](docs/RoamingNetworkOperator.md#quorum)).
  - **Co-signing:** `history.CoSign(changeSet)` lets a change set signed by an owner of one of its changes wait for
    the signatures still missing, `history.AddPendingSignatures(id, signatures)` adds more, and once its owners
    signed it, it is committed; `history.Withdraw(withdrawal)` withdraws it, signed by an owner
    (`RoamingNetworkChangeSetWithdrawal.Create(…)`). The store keeps the change sets waiting (SPECIFICATION.md,
    section 4.2).
- **Rebase:** `rn2.TryRebase(cs, …)` prepares a change set of an older version again, unless it conflicts;
  the rebased change set is unsigned, its owners sign it again. It names the one it was prepared from in
  `metadata.rebasedFrom` by its `@id` and ETags, which everyone calculates again; committed, it answers that one as
  committed. Only old values tell that a change set committed meanwhile changed what it changes: a change set with a
  change, but an `Add` or `AddElement`, without old value is not rebased, and one naming `rebasedFrom` with such a
  change is refused.
- **Signatures:** `Sign(…)` and `VerifySignature(…)` over canonical JSON (COSE algorithms of Styx);
  an optional `VerifyChangeSetSignature` checks them in addition. What is signed, and in which version, the
  versioned JSON-LD context of the signed object names, e.g. `https://open.charging.cloud/contexts/wwcp/roamingNetwork/changeSet/v3`:
  it is part of every signature input and identification, also where the object is embedded; signatures name
  no profile and no encoding (SPECIFICATION.md, section 4).
- **Wire:** JSON and CBOR; `RoamingNetworkChangeSetLimits` bound bytes, depth, changes, signatures and preconditions (by default 16 MiB, 32, 10,000, 16 and 1,000).

## History and sync

There is no leader: every server commits change sets signed by their owners, takes the commits
of the others, and merges the tips that do not conflict, deterministically, so that all servers
make the same merge commits.

```csharp
var server1 = RoamingNetworkHistory.Start(rn1);
RoamingNetworkHistory.TryFromSnapshot(server1.ToSnapshotJSON(), out var server2, out _);

var result  = server1.Commit(cs);                         // Committed, AlreadyCommitted, Refused, Conflict

server1.TryGetMissingCommits(server2!.HaveIds(), out var commits, out _);
server2.TryAppend(commits!, out _, out _);                // and merged with the tips of server 2
```

- **Commits:** a change set, its `parentIds`, its revision and the ETags of the result: `json`, `cbor` and its
  `effectiveTree` ETags (below); a commit without them is refused (context `…/roamingNetwork/commit/v3`).
  The id is the SHA-256 of the commit's canonical JSON without signatures; it is checked when read.
  The revision is one more than the highest one of the parents.
- **Commit:** `Commit(cs)` commits a change set to the version it was made for, named by its before
  ETags: the head, another tip, or an older commit, which then starts a branch. Signed change sets
  are not rebased: they are committed where they fit, and merged. The keys it is signed by must be valid at
  its `createdAt` and when the server takes it (`Commit(cs, At: …)`, now by default), and it must not be created
  later than then; made for an older version, it is refused when a tip it would be merged with removed a key it is
  signed by, or that key expired there: a removed key signs nothing into the head through an older version.
- **No conflict from a change set:** made for another version than the head, a change set is committed only when its
  commit merges with the head, as a merge calculates it (values, preconditions, revoked keys); otherwise the result is
  `Conflict`, with the `Conflicts`, and nothing is stored: the owner prepares it again for the head (`TryRebase`).
  So nobody makes a branch that conflicts with the head and outgrows it, rolling the others back; a change set on a
  side tip that resolves a conflict is taken. The version must also be at most `MaxRevisionsBehindHead` revisions
  behind the head (1,000 by default) and follow the commit of the latest checkpoint, else it is refused. Commits of
  other servers are appended whatever they follow: tips conflict only where two servers took conflicting change sets.
- **Tips and merges:** the tips are the commits no other one follows, ordered by revision, then by id;
  the head is the first one, its version is `Head.RoamingNetwork`. The first two tips that do not
  conflict are merged into a merge commit with both as `parentIds`: a three-way merge with their best
  common ancestor, entity by entity, found by their identifications as their types compare them
  (`DE-ABC` and `DE*ABC` are the same e-mobility provider), and property by property, written as an unsigned change set from
  the first one; everyone can calculate it, and `TryAppend` checks it. Tips also conflict where a change set
  of one is signed by a key both had before they parted that the other one removed, or which expired there
  (`RevokedKey`). Conflicting tips stay, with their
  `Conflicts` (`{kind, entityType, entityId, propertyName?, base, left, right}`), until the owner commits
  a change set to one of them that resolves the conflict, e.g. taking the value of the other one. A pair of
  conflicting tips is merged once, not again with every commit (`MergeCalculations` counts the merges), and the
  common ancestors are found by one walk from both, the higher revisions first, back to where they parted only.
- **Several best common ancestors**, e.g. after a conflict was resolved on two servers, are merged into
  a virtual merge base, as git's recursive strategy does. Where they conflict, it has a conflict marker
  (`{"@conflict": {base, left, right}}`, also the `base` of a conflict there): the tips merge if they
  resolved it alike, and conflict otherwise.
- **Exchange:** `HaveIds()` names the tips and a sample of older commits, at most `DefaultMaxHaveIds` (1,000),
  `TryGetMissingCommits(have)` returns what is missing there, parents first, at most a page: as each commit knows how
  many of the first commits it is or follows, only the commits after those are walked, so a page costs about what it
  returns; and `TryAppend(commits)` takes them and merges afterwards.
- **Readers** take an immutable view of the history and never wait for a commit, which holds the history for all of
  its time, merges and syncing to the disk included: the head, the tips with their versions, the commits, the
  attestations, the checkpoints and the proofs of commits, the snapshot of a checkpoint (a version no longer kept is
  calculated again for the reader), the archive, and the change sets waiting for signatures, whose signatures are
  checked once per change set, signatures, tips and checkpoints (`PendingChangeSetChecks` counts the checks).
- **Commit signatures:** several parties sign a commit, each on its own and in any order, with a `role`
  (`leader`, `roamingNetworkOperator`, `chargingStationOperator`, …), an optional `signer` and `signedAt`:
  a server through `Start(network, Signers: […])` or `history.Signers`, a roaming network operator that
  checked the data of a charging station operator later through `commit.CreateSignature(…)` and
  `TryAddSignatures(…)`. A signature covers the commit and the signatures of its change set; adding one
  does not change the commit id. `TryAppend` verifies every signature (`VerifyCommitSignature`, given the commit, the
  version it leads to and the signature) and may require roles (`RequiredSignatureRoles`); `OnCommitSignatures` tells of
  new ones.
- **Appending:** a commit's parents must be known; one with one parent must be signed by its owners and
  lead to its ETags, a merge commit must be the merge of its parents.
- **Snapshot:** now and complete, for the first sync: `{timestamp, commit, roamingNetwork, effectiveLastChanges?,
  runtimeStatus}`. `TryFromSnapshot` checks the commit id, recomputes the ETags of the network and takes the runtime
  status as the server's; changes follow as commits since. `runtimeStatus=false` leaves the status out.
  `effectiveLastChanges` are the floors of the last changes of effective members, which are not content either, so
  that their last changes never go back ([docs/](docs/README.md#templates-and-effective-members)).
- **Announcements:** `OnCommitAnnouncement` tells of every commit a history takes, in order:
  timestamp, commit id, parent ids, revision, description.
- **Runtime status:** `history.RuntimeStatus` sets and reads the status of the head's entities by name,
  `TryUpdate(kind, entityType, entityId, value, timestamp, …)`: an older timestamp is `Outdated`,
  the same value `Unchanged`, a later one than now `Scheduled`. `OnStatusUpdate` tells of every change,
  also of one set at the entity, and of a planned status when it is due; `OnStatusPlanned` tells of a status when it
  is planned, e.g. a reservation or an announced maintenance. A status update of another server,
  `TryUpdate(statusUpdate, …)`, is taken with its timestamp.
- **Group status:** the status of a group is set manually, or calculated by a delegate from the status of its
  members, e.g. `history.RuntimeStatus.CalculateStatus(groupId, POIGroupStatus.OfEVSEs)`; then the delegate has
  the say, and every other status of the group is refused. See [docs/](docs/README.md#calculated-status-of-groups).

### Checkpoints

A checkpoint is a signed statement that a commit, and every commit it follows, is part of the history
([SPECIFICATION.md](SPECIFICATION.md), section 10). Checkpoints form one line per roaming network, each naming
the one before, while the commits form a graph; they are lasting evidence, e.g. for a driver who disputes an
invoice months later, and starting points for servers that join.

```csharp
history.CheckpointSigners = [ new RoamingNetworkCommitSigner(rnoKey, rnoKeyId, COSEAlgorithm.ES256,
                                                             RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator) ];

history.TryMakeCheckpoint(out var checkpoint, out _);          // e.g. every hour, when there are new commits
history.TryGetCommitProof(commitId, out var proof, out _);       // { checkpointId, leaf, @index, @size, @auditPath }
proof.Verify(checkpoint, out _);
```

- **Content:** `epoch` (1), `sequence`, `previousId`, the commit with its revision and ETags, and `commits`, the
  RFC 9162 Merkle tree hash of the commits since the previous checkpoint, each leaf `{commitId, eTags, revision}`.
  The id is the SHA-256 of its canonical JSON without signatures (with its context `…/roamingNetwork/checkpoint/v1`).
- **Signatures:** the roaming network operator signs first (`CheckpointSigners`), witnesses later
  (`TryWitness(checkpointId, witness, …)`, which signs only checkpoints whose commits the history took one by one,
  not the first one of a history started from a snapshot). A witness is its key and its journal,
  `new RoamingNetworkWitness(signer, new RoamingNetworkWitnessJournal(path))`, one per witness for all its histories:
  the journal keeps every checkpoint signed, written through before the signature is given, and refuses another one
  of a sequence signed, one the history signs from cannot tell is of the line signed last (it must hold that
  checkpoint), and one of an epoch not starting from the final checkpoint signed of the epoch before
  (SPECIFICATION.md, section 10.2). `TryAddCheckpoint` checks a checkpoint of another server against the history: its commit, the
  commits since the previous one, its place in the line, every signature (`VerifyCheckpointSignature`) and the
  roles required; another checkpoint of a sequence held is refused as a split view.
- **Joining:** `TryGetCheckpointSnapshotJSON(checkpointId, …)` gives the version of its commit, without runtime status;
  `RoamingNetworkHistory.TryFromCheckpointSnapshot(snapshot, …)` starts a history from it, the checkpoint checked as the
  first of its line.
- **Persistence:** checkpoints are written to the log and kept when compacting, also those of commits dropped.

### Proofs of charging stations

A driver's app gets one small document with everything the roaming network says about a charging station as it is
at runtime, and checks it offline against an attestation of the roaming network operator
([SPECIFICATION.md](SPECIFICATION.md), section 8):

```csharp
history.AttestationSigners = [ new RoamingNetworkCommitSigner(rnoKey, rnoKeyId, COSEAlgorithm.ES256,
                                                              RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator) ];

history.TryGetChargingStationProof(stationId, out var proof, out _);       // or of an EVSE, or ?hashAlgorithm=sha512

// In the app, with the key of the roaming network operator it trusts:
RoamingNetworkProof.TryParse(text, out var received, out _);
received.Verify(attestation => attestation.VerifySignature(rnoPublicKey, rnoKeyId, out _), out var by, out _);
received.Given("chargingStationOperators", "chargingPools", "chargingStations");   // the station, attested
```

- **Effective tree:** a hash tree along the entities of the effective content of a version, each child array (the
  operators of the network, the pools of an operator, …) an RFC 9162 Merkle tree of its children's skeletons. Its root
  is the `effectiveTree` ETag of the version and of its commit, one per hash algorithm the roaming network names in
  `treeHashAlgorithms` (`["sha256"]` by default, changed by the roaming network operator). `ToEffectiveContentJSON()`
  is what it hashes, `EffectiveTree(algorithm)` the tree. Entities keep their digests, so a version hashes only the
  entities new in it and the paths to the root; a change reads again only the charging pools it changes, the others
  of its operator are kept with everything they have, also their listeners of the runtime status.
- **Proofs:** the roaming network pruned, every child array complete, pruned to its root, or partial with the leaves
  it gives and their audit paths. A charging station proof gives the station with its EVSEs completely, the
  skeletons of its pool and operator, the charging tariffs its EVSEs take, the manufacturers with the models,
  transparency software and certificates it and its energy meters name, in the skeletons of their bodies, its parking
  spaces and the grid connection point of its pool, and embeds `commitId` and `revision`, so that the proof of the commit
  in a checkpoint keeps it evidence for months.
- **Attestations:** `{roamingNetworkId, commitId, revision, eTag, role, signer, signedAt, validUntil}`, signed
  (context `…/roamingNetwork/attestation/v1`). The `AttestationSigners` attest every new head, valid for
  `AttestationValidity` (15 minutes); `RefreshAttestations()` attests it again after `AttestationInterval` (5
  minutes), e.g. called every minute. `TryAddAttestation(…)` takes those of another server for a commit held, whose
  version has the attested ETag, with a signature `VerifyAttestation` trusts; `OnAttestation` tells of every one.
- **Key statements, certificates and trust anchors:** the roaming network operator states its identity keys and its
  `minConsensus` in a `keyStatement`, signed with one of its identity keys, or with a quorum by those of `minConsensus`
  holders (`RoamingNetworkKeyStatement.Create(…)`, `WithSignature(…)`), and each holder certifies its own signing
  keys with one of its identity keys (`RoamingNetworkSigningKeyCertificate.Create(…)`, as `signingKeyCertificates`),
  so that it renews them alone; both are committed as properties of the operator, so that every proof gives them.
  Signing keys may name `usages` (`infrastructure`, `tariffs`, `priceStatements`, `models`, `software`, `certificates`, `payments`, `party`), e.g. one key of a charging
  station operator for its pools and one for its tariffs. An app scans the QR code of the trust anchor (`GET ~/RNs/{id}/trustAnchor`): `WWCP/TA-2:` and the
  Base45 of its CBOR, with the network, its name and description, the thumbprints of the identity
  keys per holder and the `minConsensus` (`RoamingNetworkTrustAnchor.TryParse(text, …)`; the URI
  `https://hub.example/poi/RNs/rn1?keys=<@id>,<@id>;<@id>,…&alsoAt=…` is read as well, the holders separated by `,`,
  the keys of one holder by `;`), at one URL or more, e.g. a mirror for when the hub is down
  (`RoamingNetwork.CreateTrustAnchor(keyStatement, url, mirrorURL)`), and verifies proofs with `proof.Verify(anchor, …)`:
  only the thumbprints, which of them one holder holds, and the `minConsensus` are pinned. The holders are counted as
  the trust anchor names them, never as a key statement names them, and a key keeps its holder. The holders and the
  quorum change by change sets of the operator, signed by the quorum before and by every new identity key: one holder
  alone, a second joining, two of three (`examples/exampleA1.md`); the quorum fits the keys in every version, not
  between the changes of one change set. A `RoamingShareholder` is such a holder on its own machine, its name with
  its identity and its signing key pair and the URL of its copy: it states and co-signs key statements
  (`StateKeys(…)`, `CoSign(…)`), certifies its signing key (`CertifySigningKey(…)`), signs change sets
  (`SignWithIdentityKey(…)`, `SignWithSigningKey(…)`) and commits (`CommitSignerFor(…)`); `RoamingNetwork.Admit(…)`
  prepares the one change set by which one more of them holds the keys, `RoamingNetwork.Dismiss(…)` the one by which
  one of them holds them no longer: two of three dismiss the third, of two the one leaving signs as well. A history
  refuses a commit signed by a key that commit takes its role from, e.g. the signing key of a shareholder dismissed
  or one replaced: `history.Signers` is changed first. A roaming network names the URLs of its copies in `urls`
  (`RoamingNetwork.URLs`, `POINetworkURLs`), which its trust anchor takes; and whoever pinned older keys follows the
  key statements one after the other (`RoamingNetworkHistory.KeyStatements()`, `GET ~/RNs/{id}/keyStatements`,
  `RoamingNetworkKeyStatement.TryVerifyChain(…)`). A key statement may carry signatures of identity keys of the one
  before that it names no longer, e.g. of a key replaced by one of another holder (`statement.WithSignature(…)`):
  verified alone they are passed over and count for nothing, followed after the one before they lead on from it.
- **Trust contexts ([SPECIFICATION.md](SPECIFICATION.md), section 13.1):** an app that lets its users import a trust anchor before they trust its keys verifies not
  against that anchor, which trusts every identity key it pins, but against a context it evaluates of the keys it
  trusts locally, as WWCP_POI.TS 0.1.1 does (`TrustContext`): `RoamingNetworkTrustContext.Evaluate(anchor,
  keyStatement, trustedKeyIds, operatorIdentityKeys, at)` reports the signatures, the signers, the quorum and the
  validity of the key statement apart (`CanTrustKeys` lets it import validly signed data without a quorum), and gives
  the context only where all of them hold; `TryCreate(…)` the same. Of the holders of the trust anchor the context
  keeps the keys trusted, two of one holder counting once, and binds the roaming network, its operator, the content of
  the key statement (`GetContentBytes()`) and the time it was evaluated at. `proof.Verify(context, …)`,
  `proof.Verify(checkpoint, context, …)` and `history.VerifyHead(context, …)` take it in place of a trust anchor;
  another key statement, even one signed genuinely, or another time needs another context. The app keeps its
  decisions and evaluates a context of them for every verification: a context is no revocation and is not stored.
- **Session, meter and price publication verification ([SPECIFICATION.md](SPECIFICATION.md), sections 13.2, 13.3 and 14):** `proof.TryVerify(context, out verification, …)`
  gives the attestations counted, their holders and `ValidUntil`, the earliest end of the key statement, the
  attestations and the keys certifying them; in an epoch a verified trust transition opened, a proof must name its
  commit as the epoch identifies it, and only attestations of its algorithms, signed once it began, count.
  `VerifiedChargingStation` gives what a proof attests of a station, its tariffs and the signing keys of its CPO, and
  its current prices (`TryGetCurrentPrices`); `VerifiedChargingTariffOffers` (`SPECIFICATION.md`, section 14.7) verifies an
  offer proof (`history.TryGetOfferProof(…)`, `GET ~/RNs/{id}/EVSEs/{EVSE_Id}/offerProof?eMobilityProviderId=…`), proving
  all covering and applicable offers of the operator and of an optional e-mobility provider, their precedence and the
  absence of withheld offers (`exhaustionStatus` and `sessionEligibility` remaining `"not-proven"`); and `ChargingSessionCost`
  (`SPECIFICATION.md`, section 14.8, `"wwcp-poi-tariff-calculation/v1"`) calculates deterministic session costs across
  effective tariffs, price statement overrides and charging tariff offers (`restrictions` in the pool's IANA time zone,
  `stepSize` increments, `vat`, `minPrice`/`maxPrice`, and exact `System.Decimal` minor-unit rounding). `VerifiedMeterKeyBinding` binds the one measurement key of an EVSE-embedded meter, station-level `energyMeters` entry, or measurement-signing `ChargingStation` (`meterSource`: `"evse-meter"`, `"station-meter"`, `"charging-station"`)
  of a given serial number across COSE and metrology curves (`secp256r1`, `secp384r1`, `secp521r1`, `secp256k1`, `secp192r1`/`k1`, `secp224r1`/`k1`, Brainpool `r1`/`t1`, `Ed25519`, `Ed448`, `ML-DSA-44`/`65`/`87`), X.509 `certificateChain`s (with optional caller-pinned CA roots) and `signatureMethods` (`OCMF`, `EDL40`, etc.), as SubjectPublicKeyInfo or COSE key with one canonical identity, never searching other
  meters, sources or keys. `HistoricalMeterEvidence` (`historicalMeterEvidence/v1`) verifies the keys of a meter at the signed
  times of measurements with the operator of that time, under the current local authorization or a
  `HistoricalTrustContext` of a saved key statement, its publication in checkpoints (`AuthorizedCheckpoint`) as the
  verifier's own witnesses and revocations require. `AuthorizedChargingDocumentKeys` gives the keys of a CPO that may
  sign `chargeTransparencyRecords`. `SessionPriceAgreement` and `SessionPriceEvidence` (`sessionPriceAgreement/v1`,
  `sessionPriceEvidence/v1`) let a CPO assign a price of its price statements to a session and a verifier check it
  apart from its publication - of the simple profile of gross rates (`chargy-gross-rates/v1`) a session paid ad hoc
  (`adhoc`), of the profile of contracts (`chargy-contract-gross-rates/v1`) of the same rates one started through an
  e-mobility provider (`contract`), the price the CPO charges the provider, not the one the provider charges its
  customer: one element without
  restrictions of an energy, a flat and a time component, each once at most, energy and time in a step size and a flat
  fee in none, as a FLAT price component has none; `PricePublicationReceipt` (`pricePublicationReceipt/v1`, signed by a key that may sign
  `witnessPublications`) lets an independent witness state that it retrieved the price publicly, and
  `PricePublicationVerification` counts the organizations of a `WitnessPublicationPolicy` the verifier accepted
  (`witnessPublicationPolicy/v1`) whose receipts, their clock error included, are before the signed start, no key or
  identity of the RNO or the CPO among them; and `CustomerConsent` / `CustomerConsentReceipt` (`customerConsent/v1`,
  `customerConsentReceipt/v1`, `SPECIFICATION.md`, section 14.9) prove bilateral pre-start customer consent with a
  per-session ephemeral COSE key (`"bilateral-receipt-verified"`, or `"driver-pinned-receipt-verified"` when pinned by
  local `CustomerConsentPolicy`) without persistent customer identifiers. `TrustTransition` (`trustTransition/v1`) delegates trust to a next trust anchor and
  operator, signed by quorums of the holders of both, optionally opening the next epoch; `VerifiedTrustTransition`
  gives the context of it. Each is made here as WWCP_POI.TS verifies it, of its vectors in `WWCP_POI3_Tests/Vectors/TS`;
  the local journal of the versions an app observed is the app's and stays in WWCP_POI.TS.

### Price statements

The price status of a charging pool, a charging station or an EVSE, signed by its charging station operator when it
sets it ([SPECIFICATION.md](SPECIFICATION.md), section 12): a driver's app keeps the price of its charging session as
evidence, checked offline with the proof of the station.

```csharp
history.PriceStatementSigners = [ new RoamingNetworkCommitSigner(operatorKey, operatorKeyId, COSEAlgorithm.ES256,
                                                                 RoamingNetworkCommitSignatureRoles.ChargingStationOperator, "DE*GEF") ];

// Every change of a price status of an entity of DE*GEF is stated now:
history.RuntimeStatus.TryUpdate(POIRuntimeStatusKind.PriceStatus, "EVSE", "DE*GEF*E1*1", prices.Text, now, out _, out _);

// In the app, with the proof of the station and the identity keys of the trust anchor:
RoamingNetworkPriceStatement.TryParse(text, out var statement, out _);
statement.TryVerify(proof, anchor.IdentityKeyIds, out var attestation, out var error, MinConsensus: anchor.MinConsensus);
```

- **Chain:** every entity has one of its own: `sequence` 0, 1, …, each statement naming the digest of the one before
  (`previous`) and the latest checkpoint known (`after`). `TryAddPriceStatement(…)` takes those of another server:
  signed by a signing key of the operator of the entity, naming its tariffs, not over, and following the current one;
  another one of the same sequence is refused as a split view. Taken, it sets the price status. With a
  `PriceStatementValidity` (none by default: valid until the next one), `RefreshPriceStatements()` states the price
  status anew before a statement ends. `OnPriceStatement` tells of every one; `PriceStatementsOf(stationId)` gives
  those of the pool, the station and its EVSEs.
- **Checkpoints:** a checkpoint names the price statements taken since the one before by their tree,
  `priceStatements: {@merkleRoot, @size}`, and `TryGetPriceStatementProof(checkpointId, digest, …)` proves one of them.
  Taking a checkpoint along with its statements checks them, `TryAddCheckpointPriceStatements(…)` later; a witness signs
  a checkpoint naming statements only then.
- **Persistence:** statements are written to the log, and those of checkpoints kept with them when compacting, so that
  a chain goes on after a restart.

### Epochs

A history goes on under new algorithms in a new **epoch** ([SPECIFICATION.md](SPECIFICATION.md), section 11), e.g.
with SHA-512 identifications and post-quantum ML-DSA signatures, instead of starting anew:

```csharp
var profiles = new RoamingNetworkEpochProfiles(ETagHashAlgorithm.SHA512, [ "Ed25519", "ML-DSA-65" ]);

history.TryCloseEpoch(profiles, out var final, out _);                     // the final checkpoint names the next epoch
history.TryStartNextEpoch(out var next, out _, Signers: [ pqSigner ]);      // its genesis: the version of the final checkpoint
poiAPI.TryServeNextEpoch(next, out _);                                      // served in place of the old one, which stays readable
```

- **Profiles:** the hash of the identifications of commits and checkpoints and of their trees (`sha256`, `sha384`
  or `sha512`; an identification of 64, 96 or 128 hexadecimal digits), and the signature algorithms the epoch accepts
  for every signature, all of them when none are named. The first epoch has SHA-256 and every algorithm.
- **Closing:** `TryCloseEpoch(…)` makes the final checkpoint of the head, the only tip, `"final": true` with
  `"next"`; the epoch takes no commit after it (`EpochStatus`: active, closing, closed).
- **The next epoch:** `TryStartNextEpoch(…)` starts it from the version of the final checkpoint: its genesis names the
  epoch and its profiles, every commit after it the epoch, and its first checkpoint the final one before
  (`PreviousEpoch`), signed with the algorithms of both epochs. Every server makes the same genesis; the runtime status
  goes along, and the current price statements signed with an algorithm of the next epoch. The chains of the others go
  on: the next statement of their entity names the last one of the epoch before, unchecked across the epochs.

### Persistence and retention

A history keeps itself in a store, an `IRoamingNetworkHistoryStore`, and is loaded from it after a restart:

```csharp
using var store   = new RoamingNetworkHistoryFileStore  ("data/rn1");          // one directory per roaming network
using var archive = new RoamingNetworkHistoryFileArchive("data/rn1-archive");  // what compacting drops

var history = RoamingNetworkHistory.TryLoad(store, out var loaded, out _, Archive: archive)
                  ? loaded!
                  : RoamingNetworkHistory.Start(rn1, Store: store, Archive: archive,
                                                Retention: new RoamingNetworkHistoryRetention { RetainCommits = 1000 });
```

- **Content:** a base, the snapshot of the root with its runtime status and the floors of the last changes of its
  effective members, and a log since, one entry per line:
  every commit, signatures added later, and every change of the runtime status. Commits and signatures
  are written, and synced to the disk, before the history shows them: a store failing refuses the commit.
  Status updates are synced in batches (`StatusFlushInterval`, 1 s).
- **Files:** `CURRENT` names a generation `gen-NNNNNN` with `base.json` and `log.jsonl`. A last line written
  only partly by a crash is dropped when loading; compacting writes a new generation completely before
  `CURRENT` names it. The file `LOCK` keeps a second store from the directory.
- **Numbers:** written as canonical JSON, as the API's responses and the WebSocket messages are, so every
  number is read back as it was: a decimal with exactly its decimal places (`150000`, not `150000.0`, which
  canonical JSON and CBOR, and so the ETags, would tell apart) and a coordinate as the double it was.
  Every `ToJSON()` - of an entity, a roaming network, a change set (and so of a commit), a snapshot - writes a
  decimal without decimal places as the integer it is, as canonical JSON does: `ToString()` of it reads back as
  it was, too, with its ETags, signatures and identification, where Newtonsoft would write `150000.0` for the
  decimal. And the JSON of an entity is the very JSON read again from its text, also for `JToken.DeepEquals`.
  Whether something changed - of a merge, of the differences an importer commits, of what templates give - compares
  numbers by what they are worth: an importer computing a price of 6.0 per hour from 0.1 per minute does not change
  the price 6. Whether a value is still the old value of a change compares it as content (see Old values).
- **Loading:** `TryLoad` checks every commit again (owners' signatures, merges calculated again, ETags) and
  merges the tips afterwards, e.g. when a crash came before a merge commit was written.
- **Retention:** a history keeps the versions of its root, its tips, every `VersionCheckpointInterval`-th
  revision and its `RecentVersions` latest commits, and calculates others again when needed.
  `Compact()`, or the history itself once the log has `CompactAfterLogEntries` entries, drops the commits
  before a new root, the latest commit all tips follow at least `RetainCommits` revisions behind the head,
  and folds the runtime status into the new base. A history with checkpoints compacts only to the commit of
  one of them, so that every root is a checkpoint's commit. A server knowing only older commits starts from a
  snapshot then, and a branch older than the root can no longer be appended.
- **Archive:** with an `IRoamingNetworkHistoryArchive`, compacting keeps what it drops, one segment per compaction:
  the snapshot of the root before and the commits since, ending with the new root ([SPECIFICATION.md](SPECIFICATION.md),
  10.6). It is written before the store forgets anything; an archive failing fails the compaction. Archived commits
  are found by `TryGetArchivedCommit`, proved by `TryGetCommitProof` as before, and a segment alone gives every version
  in it again. `RoamingNetworkHistoryFileArchive` writes `segment-NNNNNN.base.json`, `segment-NNNNNN.commits.jsonl` and
  a line in `segments.jsonl` last, each synced; a last line written only partly is dropped when opening.
- **Peers** keep a history started from a snapshot in `RoamingNetworkPeerOptions.Store`, with its `Retention` and
  its `Archive`. `RoamingNetworkHistoryMemoryStore` and `RoamingNetworkHistoryMemoryArchive` keep the same content in
  memory, e.g. for tests.

`POI_API` serves a history in JSON, or in CBOR for `Accept: application/cbor` (also as request body):

| Request | Returns |
|---|---|
| `GET ~/RNs/{id}/history/head` | metadata of the head commit |
| `GET ~/RNs/{id}/history/tips` | metadata of the head and all tips, and the conflicts keeping them apart |
| `GET ~/RNs/{id}/history/haveIds` | the tips and a sample of older commits held here |
| `GET ~/RNs/{id}/history/snapshot?runtimeStatus=false` | head commit, complete network, its runtime status, and the attestations of the head (`attestations`), of the head attested last |
| `GET ~/RNs/{id}/history/commitInfos?since={commitId}&max={n}` | metadata of the commits since |
| `GET ~/RNs/{id}/history/commits?since={commitId}&max={n}` | complete commits since |
| `GET ~/RNs/{id}/history/commits?have={commitId,…}&max={n}` | complete commits missing at who holds these, parents first; at most `MaxHaveIds` (1,000) of them, 400 beyond |
| `POST ~/RNs/{id}/history/commits` `{commits: […]}` | 200 appended (how many, head, tips, conflicts), 422 one refused, 403 |
| `GET ~/RNs/{id}/history/commits/{commitId}` | one commit |
| `COMMIT ~/RNs/{id}/history/changeSets` | 201 committed, 200 already committed (the commit, the `head`, the `conflicts` left), 409 it would conflict with the head (`{status, description, head, conflicts}`), 422 refused |
| `POST ~/RNs/{id}/history/commits/{commitId}/signatures` `{signatures: […]}` | 201 added, 200 known, 403, 404, 422 invalid |
| `GET ~/RNs/{id}/history/changeSets/pending` | the change sets waiting for signatures: `{pendingChangeSets: [{status, changeSet, missing}]}` |
| `POST ~/RNs/{id}/history/changeSets/pending` | a change set signed by an owner: 202 waiting (`missing`), 201 committed, 200 committed before, 403, 422 refused |
| `GET ~/RNs/{id}/history/changeSets/pending/{changeSetId}` | one of them, 404 |
| `POST ~/RNs/{id}/history/changeSets/pending/{changeSetId}/signatures` `{signatures: […]}` | as above, 404 |
| `DELETE ~/RNs/{id}/history/changeSets/pending/{changeSetId}` (its withdrawal) | 200 withdrawn, 403, 404, 422 refused |
| `GET ~/RNs/{id}/history/checkpoints?since={sequence}&max={n}` | the checkpoints after the sequence |
| `GET ~/RNs/{id}/history/checkpoints/{checkpointId}` | one checkpoint |
| `GET ~/RNs/{id}/history/checkpoints/{checkpointId}/snapshot` | the version of its commit, to join from |
| `GET ~/RNs/{id}/history/checkpoints/{checkpointId}/commits/{commitId}/proof` | the proof of a commit in it |
| `GET ~/RNs/{id}/history/commits/{commitId}/proof` | the proof of a commit in the first checkpoint including it |
| `POST ~/RNs/{id}/history/checkpoints` `{checkpoints: […]}` | 200 taken, 403 (`AuthorizeCheckpointPush`), 422 refused |
| `POST ~/RNs/{id}/history/checkpoints/{checkpointId}/signatures` `{signatures: […]}` | 201 added, those that do not verify left out; 200 known, 403 (`AuthorizeCheckpointSignature`), 404, 422 none verifies |
| `GET ~/RNs/{id}/history/archive` | the segments of the archive, without their commit ids |
| `GET ~/RNs/{id}/history/archive/{number}` | one segment: `{info, base, commits}` |
| `GET ~/RNs/{id}/attestations` | the attestations of the head valid now: `{attestations: […]}` |
| `GET ~/RNs/{id}/keyStatement` | the key statement of the roaming network operator |
| `GET ~/RNs/{id}/keyStatements` | its key statements one after the other, the oldest the history knows of first, the one of the head last: `{keyStatements: […]}`; who pinned older keys follows them with `RoamingNetworkKeyStatement.TryVerifyChain(…)` |
| `GET ~/RNs/{id}/trustAnchor` | what an app pins: `{roamingNetworkId, identityKeyIds, minConsensus, uri, qrCode, trustAnchor}`, `identityKeyIds` per holder, `qrCode` the text of its QR code; its URLs the one of the request - or `{PublicURL}/RNs/{id}`, where whoever runs the API says where it is reached, `POI_API.PublicURL` - then the other `urls` the roaming network names |
| `GET ~/RNs/{id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/proof` | the proof of a charging station of the head, `?hashAlgorithm=` one of the network's |
| `GET ~/RNs/{id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/EVSEs/{EVSE_Id}/proof` | the proof of the charging station of an EVSE |
| `GET ~/RNs/{id}/CSs/{CS_Id}/proof`, `GET ~/RNs/{id}/EVSEs/{EVSE_Id}/proof` | the same, found by the identification alone |
| `GET ~/RNs/{id}/EVSEs/{EVSE_Id}/offerProof?eMobilityProviderId=` | the offer proof of the EVSE (`proof/v1`, [SPECIFICATION.md](SPECIFICATION.md) 8.4 and 14.7), optionally including an e-mobility provider; also below the full path of the EVSE |
| `GET ~/RNs/{id}/CSs/{CS_Id}/priceStatements`, `GET ~/RNs/{id}/EVSEs/{EVSE_Id}/priceStatements` | the price statements of the pool, the station and its EVSEs, or the EVSE; also below the full path of the station |
| `GET ~/RNs/{id}/history/priceStatements` | the current price statement of every entity |
| `GET ~/RNs/{id}/EVSEs/{EVSE_Id}/evTaler`, `GET ~/RNs/{id}/CSOs/{CSO_Id}/CPs/{CP_Id}/evTaler` | how charging there is paid with EV Taler ([concepts/EVTaler.md](concepts/EVTaler.md)): the EV Taler tariff of the EVSE, the merchant of its operator and the exchanges in the tariff's currency, each with its `paymentOptionName`; of a pool its EVSEs with an EV Taler tariff and the exchanges of all of them; 404 where none. The EVSE also below the full path of its station |
| `POST ~/RNs/{id}/EVSEs/{EVSE_Id}/evTaler/sessions` `{totp, exchange, step, cap?}` | where an operator's charging station management system serves its EV Taler offers (`EVTalerOffersAPI` of `WWCP_POI3_EVTaler`, [concepts/EVTaler.md](concepts/EVTaler.md#6-asking-for-offers-over-poi_api)): 201 `{sessionId, secret, events, offer}`; 403 without the one-time password the EVSE gives right then, in the URL of its secure dynamic QR code (D8), missing, wrong or past alike, never 401: RFC 9110 lets a server answer 401 only with a `WWW-Authenticate` challenge, a scheme whose credentials go in `Authorization`, and the password is in the body (D9); 404 elsewhere |
| `GET ~/RNs/{id}/evTaler/sessions/{sessionId}/events?after=&timeout_ms=`, `POST ~/RNs/{id}/evTaler/sessions/{sessionId}/stop` | with `Authorization: Bearer <secret>`: the events of the session, waiting for the next one, and stopping it |
| `POST ~/RNs/{id}/history/priceStatements` `{priceStatements: […]}` | 200 `{taken, known, outdated, refused, refusals}`, 422 when one was refused |
| `GET ~/RNs/{id}/history/checkpoints/{checkpointId}/priceStatements` | the price statements a checkpoint names, in the order of its tree |
| `GET ~/RNs/{id}/history/checkpoints/{checkpointId}/priceStatements/{digest}/proof` | the proof of one of them |
| `GET ~/RNs/{id}/history/epoch` | the current epoch: `{epoch, profiles, status, previous?, finalCheckpointId?}` |
| `GET ~/RNs/{id}/history/epochs` | every epoch served here, in their order |
| `GET ~/RNs/{id}/history/epochs/{epoch}/checkpoints[/{checkpointId}]` | the checkpoints of an epoch, also of one closed |
| `GET ~/RNs/{id}/history/epochs/{epoch}/commits/{commitId}[/proof]` | a commit of an epoch, and its proof in a checkpoint |

Archived commits are served by `GET …/commits/{commitId}` and proved by `GET …/commits/{commitId}/proof` as well.
The requests that change something - `COMMIT`, `POST` and `DELETE` above - take a body of `application/json` or
`application/cbor` (a `charset` aside) and answer any other `Content-Type`, or none, with 415: what a page of
another site may make a browser send without asking first is neither. Every read above, `GET` and `HEAD`, is readable
from every origin (CORS `*`), as the entities below, an error as well, and `OPTIONS` answers its preflight; a change is
allowed no origin, and its answer is readable by none.

The reads that cost what they return - the snapshots of the head and of checkpoints, pages of commits and of their
metadata, segments of the archive, and views without parts not kept (below) - are heavy reads: a client makes at most
`MaxHeavyReadsPerMinute` (600) of them per minute, all at once as well, over HTTP and the WebSocket together. Beyond,
HTTP answers 429 Too Many Requests with `Retry-After`, exposed to every origin (`Access-Control-Expose-Headers`), and
the WebSocket waits for the next one, `MaxHeavyReadWait` (10 s) at most, and answers `GenericError` beyond
(`HeavyReadsRefused` counts them). A client is its address, an IPv6 one by its /64; behind a trusted proxy the one
`ClientAddressOf` says. A page of commits costs about what it returns (`CommitsLookedAt` counts the commits looked
at), also for a server catching up from the root, page by page.

It also serves the roaming networks and their entities, readable from every origin (CORS `*`), each in canonical
JSON or CBOR with the POI ETag of its representation as HTTP `ETag` (e.g. `"json:sha256:hex:…"`); a known
`If-None-Match` is answered with 304. HEAD and OPTIONS are answered for every one:

| Request | Returns |
|---|---|
| `GET ~/RNs` | the roaming networks, as `{@id, name, description}` |
| `GET ~/RNs/{RN_Id}` | the roaming network, the head of its history; with `?without=chargingStationOperators,…` without what it holds |
| `GET ~/RNs/{RN_Id}/{CSOs\|GOs\|EMPs\|CSMs\|EMMs\|POs}` | its charging station operators, grid operators, e-mobility providers, charging station manufacturers, energy meter manufacturers or parking operators, as `{@id, name, description}` |
| `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}[/CPs/{CP_Id}[/CSs/{CS_Id}[/EVSEs/{EVSE_Id}]]]` | an operator, pool, station or EVSE as its parent embeds it; a pool with `?expand=gridConnectionPoint` |
| `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}/PSs[/{PS_Id}]` | the parking spaces a charging station names, or one of them: of parking operators or of its charging station operator, each as its operator embeds it |
| `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}[/CPs/{CP_Id}[/CSs/{CS_Id}[/EVSEs/{EVSE_Id}]]]/Brands[/{Brand_Id}]` | the brands of an operator, pool, station or EVSE, its own, or one of them |
| `GET ~/RNs/{RN_Id}/GOs/{GO_Id}[/GCPs/{GCP_Id}]` | a grid operator, or one of its grid connection points |
| `GET ~/RNs/{RN_Id}/{EMPs\|CSMs\|EMMs\|POs}/{Id}` | an e-mobility provider, charging station manufacturer, energy meter manufacturer or parking operator; a manufacturer with `?without=chargingStationModels` or `energyMeterModels` without its models |
| `GET ~/RNs/{RN_Id}/{CSMs\|EMMs}/{Id}/models[/{Model_Id}]` | the models of a charging station or energy meter manufacturer, or one of them |
| `GET ~/RNs/{RN_Id}/{CPs\|CSs\|EVSEs}/{Id}` | `307 Temporary Redirect` to where a charging pool, station or EVSE is, below its operator, the query kept |
| `GET ~/RNs/{RN_Id}/CTOs/{CTO_Id}` | `307 Temporary Redirect` to a charging tariff offer below its owner, a charging station operator or an e-mobility provider |

What names a charging station or an EVSE names it by its identification only: a group or an offer, a parking
garage, space or sensor of a parking operator. `~/RNs/{RN_Id}/CSs/{CS_Id}` finds it in the roaming network, e.g. for
a link, and redirects to `~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/CSs/{CS_Id}`, a browser as well; temporarily, as a
station may move to another pool of its operator. One not there is `404`. A charging tariff offer is found by
`~/RNs/{RN_Id}/CTOs/{CTO_Id}` as well: the offers covering an EVSE are of its operator and of e-mobility providers,
and their identifications, unique in the roaming network, name no owner.

Versions are immutable and their runtime status is no part of these representations, so each one is calculated
once per version and format and kept as long as the version is referenced; an entity a commit does not change is
the same object in the new version and keeps its representations. A 304 costs a lookup. Only an expanded view is
calculated for every request. Of the views without parts (`?without=…`), every combination one of its own, at most
`MaxOmissionViews` (16) are kept per version, the ones asked for last; another one lets go of the one asked for least
recently, and calculating one is a heavy read (`OmissionViewsCalculated` counts them).

### Query

The lists are the QUERY interface, beside the synchronization above: `GET ~/RNs/{RN_Id}/CPs` lists the charging
pools of all charging station operators of a roaming network, each as its operator embeds it, with
`chargingStationOperator: {@id, name}`; `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}?without=chargingPools` is the operator
without them, so that a large one is not read whole to show what it says of itself. So is the roaming network
without any of `chargingStationOperators`, `gridOperators`, `eMobilityProviders`, `chargingStationManufacturers`,
`energyMeterManufacturers` and `parkingOperators`, each listed by `~/RNs/{RN_Id}/{CSOs|GOs|EMPs|CSMs|EMMs|POs}`, with its `eTags`, the ones of all of it;
and
`GET ~/RNs/{RN_Id}/GOs/{GO_Id}?without=gridConnectionPoints,energyMeterTemplates,energyMeterGroups`, and `GET ~/RNs/{RN_Id}/GOs/{GO_Id}/{GCPs|EMTs|EMGs}`
lists them, the grid connection points as they are at runtime, `?view=stored` as the grid operator embeds them; a
charging station operator without any of `chargingTariffs`, its templates (`EVSETemplates`, `chargingStationTemplates`,
`chargingPoolTemplates`, `chargingTariffTemplates`, `energyMeterTemplates`), its groups (`chargingTariffGroups`,
`chargingPoolGroups`, `chargingStationGroups`, `EVSEGroups`, `energyMeterGroups`) and `chargingTariffOffers` as well,
listed by `~/RNs/{RN_Id}/CSOs/{CSO_Id}/{CTs|EVSETs|CSTs|CPTs|CTTs|EMTs|CTGs|CPGs|CSGs|EVSEGs|EMGs|CTOs}`, each of them
below it, e.g. `…/CTs/{CT_Id}`; an e-mobility provider without any of its groups and `chargingTariffOffers`, listed by
`~/RNs/{RN_Id}/EMPs/{EMP_Id}/{EVSEGs|CSGs|CPGs|CTOs}`; and a parking operator without any of `parkingGarages`,
`parkingSpaces`, `parkingSpaceTemplates`, `parkingSpaceGroups`, `parkingSensors` and `parkingProducts`, e.g.
`?without=parkingSpaces,parkingSensors`, listed by `~/RNs/{RN_Id}/POs/{PO_Id}/{PGs|PSs|PSTs|PSGs|PSNs|PPs}`, each of
them below it, e.g. `…/PSs/{PS_Id}`. The parking spaces a
charging station names, whoever defines them, are listed by `…/CSs/{CS_Id}/PSs`. A charging pool, a charging
station, an EVSE, a charging tariff and `CPs` are served with the properties their templates give them, the effective ones; a charging
pool, and what it embeds, with `?view=stored` as its operator embeds it, with the ETag a precondition names (`CPs`,
the search, refuses it). The brands of a charging station
operator, pool, station or EVSE, its own, are listed by `…/Brands` below it, e.g.
`~/RNs/{RN_Id}/CSOs/{CSO_Id}/CPs/{CP_Id}/Brands`, each of them below it, `…/Brands/{Brand_Id}`. The templates a member
names, in its order, are listed below it, each with its page below its owner: `…/CPs/{CP_Id}/CPTs`,
`…/CSs/{CS_Id}/CSTs`, `…/EVSEs/{EVSE_Id}/EVSETs`, `…/CTs/{CT_Id}/CTTs` and `~/RNs/{RN_Id}/POs/{PO_Id}/PSs/{PS_Id}/PSTs`;
so are the groups it is in, `…/CPGs`, `…/CSGs`, `…/EVSEGs` and `…/PSGs`, and the charging tariff offers covering it,
`…/CTOs` (`?applicable=true`, also `&at=`, those that apply now or then). Every list, `~/RNs`,
`~/RNs/{RN_Id}/{CSOs|GOs|EMPs|CSMs|EMMs|POs}` and
the lists of what an operator embeds as well, takes:

| Parameter | |
|---|---|
| `match` | words separated by spaces or commas, each contained in a text of an entry, case-insensitively; a word starting with `!` must not be; given more than once, all of them; at most `MaxMatchWords` (16) words of `MaxMatchLength` (256) characters together, 400 beyond |
| `operatorId` | `CPs` only: the charging pools of one charging station operator |
| `offset`, `limit` | the part of the matching entries; `limit` from 1 to `MaxListLimit` (1,000), 400 beyond; without it, at most `MaxListLimit` of them |

Entries are in the natural order of their identifications, a run of digits by its number: `P1`, `P2`, `P10`. What
an entity embeds stays in their ordinal order, the one of its canonical JSON and its ETag. `X-Total-Count` says how
many entries the list has,
`X-Filtered-Count` how many match, and `Link` names the `next` and the `prev` page; the `ETag` is the one of the
returned content. A list without any of them is kept with its version, as above, and returned whole.

`new POI_API(HTTPServer, RootPath: "/poi", HTMLView: …)` serves all of it below a path of its own, e.g. beside a web
interface. With an `HTMLView`, a request for a list or an entity that prefers `text/html` to JSON and CBOR - a browser opening
its URL - is answered by it, e.g. with the page of a web frontend that asks the same URL for the data; every other
request, also one without an `Accept` header field or with `*/*`, gets JSON or CBOR. The RoamingHub serves its
roaming networks so, below `/poi`.

Submitting is refused unless `AuthorizeChangeSetSubmission` decides who may submit;
what a change set may change, its owners' signatures decide. Pushing commits is refused unless
`AuthorizeCommitPush` decides who may push, e.g. other servers; they are checked as every commit.
Adding commit signatures needs
`AuthorizeCommitSignature` (e.g. whether the sender has the role it signs in) and `VerifyCommitSignature`.

### WebSocket

`GET ~/RNs/{id}/history/ws` upgrades to a WebSocket with OCPP-J frames,
JSON in text frames, CBOR in binary frames; every request is answered in its own format.

```
[2, "42", "commitInfos", { "since": "9f3c…", "max": 10 }]    request
[3, "42", { "commitInfos": [ … ] }]                          response
[4, "42", "NotFound", "The commit … is unknown here!", {}]   request error
```

- **Actions:** `head`, `tips`, `haveIds`, `snapshot`, `commitInfos`, `commits {since? | have?, max?}` (`have` at most `MaxHaveIds`), `commit {commitId}`,
  `pushCommits {commits}` → `{appended, head, tips, conflicts?, description?}`, `pushStatusUpdates` (below),
  `commitChangeSet {changeSet}` → `{status, …, head, conflicts?}`, `runtimeStatus`,
  `signCommit {commitId, signatures}` → `{commitId, signatures, added}`; checkpoints: `checkpoints {since?, max?}`
  or `{latest: true}`, `checkpoint {checkpointId}`, `checkpointSnapshot {checkpointId}`, `commitProof {commitId,
  checkpointId?}`, `signCheckpoint {checkpointId, signatures}`, `pushCheckpoints {checkpoints}`; archive: `archive`, `archiveSegment {number}`;
  proofs: `attestations`, `keyStatements`, `chargingStationProof {chargingStationId | EVSEId, hashAlgorithm?}`, `offerProof {EVSEId, eMobilityProviderId?, hashAlgorithm?}`; price statements:
  `priceStatements {chargingStationId | EVSEId}?`, `addPriceStatements {priceStatements}`, `checkpointPriceStatements
  {checkpointId}`, `priceStatementProof {checkpointId, digest}`; `pushCheckpoints` takes `priceStatements` as well;
  epochs: `epoch`; co-signing: `pendingChangeSets`, `pendingChangeSet {changeSetId}`, `coSignChangeSet {changeSet}`,
  `addPendingSignatures {changeSetId, signatures}`, `withdrawChangeSet {withdrawal}` → `{status, changeSet?, missing?,
  commitId?, description?}`.
- **Subscriptions:** `topics` lists them, `subscribe`/`unsubscribe {topics: […]}` change them:
  `commitAnnouncements`, `commits` (complete; above `MaxPushedCommitSize` only announced),
  `commitSignatures` (`{commitId, signatures, changeSetSignatures?}` added later), `checkpoints`, `checkpointSignatures`, `attestations`, `adminStatusUpdates`,
  `statusUpdates`, `energyStatusUpdates`, `priceStatusUpdates`, `priceStatements`, `pendingChangeSets`, and those whoever runs the API added to the WebSocket of
  every history (`POI_API.AddHistoryTopic`, pushed with `PushToHistorySubscribers`). Pushes are sends, `[6, "p1", action, payload]`,
  in the format of the last `subscribe`. They end with the connection; a client that falls more than
  `MaxQueuedPushes` pushes or `MaxQueuedPushBytes` behind is disconnected and catches up after reconnecting.
- **Async:** requests are processed concurrently, up to `MaxConcurrentRequests` per connection;
  answers come when ready and are matched by their id. A connection's requests are cancelled when it closes.
- **setStatus** `{kind, entityType, entityId, value, timestamp?, dataSource?}` → `{result, description?, current?}`,
  allowed as `AuthorizeStatusUpdate` decides (refused without it).
  `kind` is `adminStatus`, `status`, `energyStatus`, whose `value` is an object `{used, available, storedEnergy?, currentVoltage?, remainingChargingTime?}`,
  or `priceStatus`, whose `value` is an object `{prices: [{chargingTariffId, elements}, …]}`.
  Status updates come often, e.g. within a minute as the AFIR asks: send them as one batch.
- **pushStatusUpdates** `{statusUpdates: […]}` → `{results: [{result, description?}, …]}`: status updates of
  another server, as the topics push them, up to `MaxBatchSize`, each allowed as `AuthorizeStatusPush` decides
  (refused without it), e.g. only for the operators that server hosts. They are taken with their timestamps:
  the latest status of an entity wins, wherever it was set.
- **Batches:** messages of the same action aggregate, of the actions that change something or set a status:
  `setStatus`, `commitChangeSet`, `signCommit`, `signCheckpoint`, `coSignChangeSet`, `addPendingSignatures` and
  `withdrawChangeSet` (`AddCommand(…, Batches: true)`); a batch of another action, e.g. a read, is refused with
  `NotSupported`. A request `{batch: [p1, p2, …]}` runs per payload,
  in order, and is answered with `{batch: [r1, {error: {code, description, details}}, …]}`, up to `MaxBatchSize`.
  Once the answers exceed `MaxBatchResponseBytes` (4 MiB), the payloads left are not processed, each answered with a
  `GenericError`; once the connection closes, they are not processed at all.
  Pushes of the same action that wait together go out as one `{batch: […]}`, up to the `maxBatchSize`
  of `subscribe` (1 turns it off); `PushCoalescingDelay` lets more gather.
- **Errors:** the codes of OCPP-J plus `NotFound`; an unreadable frame is answered on id `"-1"`.
- **Access:** open like the HTTP reads, unless `AuthenticateWebSocketClient` is set;
  `commitChangeSet` and the co-signing actions ask `AuthorizeChangeSetSubmission` with the upgrade request.
  An upgrade request with an `Origin` - a browser's - is refused with 403 unless the origin is the server's own
  (the host and port of its `Host`, or the host `HostAskedFor` says a trusted proxy names) or in `AllowedOrigins`;
  programs send no `Origin`.

### Peer

`RoamingNetworkPeer` keeps a history in sync with another server over its WebSocket. There is no leader:
both commit, push their commits to each other, and merge alike.

```csharp
// The trust anchor of the roaming network, e.g. as scanned from the QR code of its operator.
RoamingNetworkTrustAnchor.TryParse(scannedText, out var trustAnchor, out var error);

await using var peer = new RoamingNetworkPeer(new Uri("wss://server1/RNs/rn1/history/ws"),
                                              Options: new RoamingNetworkPeerOptions {
                                                           TrustAnchor = trustAnchor
                                                       });
await peer.StartAsync();                          // returns once caught up for the first time

var current = peer.History!.Head.RoamingNetwork;  // the current version

peer.History.Commit(current.CreateChangeSet([      // committed here, pushed to server 1, merged there
              RoamingNetworkChange.UpdateProperty(current, "dataSource", null, "v3")
          ]).Sign(rnoSigningKey, rnoSigningKeyId, COSEAlgorithm.ES256));
```

- **Sync:** subscribe first, then a snapshot (when it has no history yet: of the latest checkpoint carrying the signatures
  required, of the head otherwise), the commits it misses, naming
  those it holds (`have`), the runtime status, and then it pushes the commits the other server misses.
  Pushed commits whose parents it holds are appended, others make it fetch; new commits of its own
  history, made here or taken from elsewhere, are pushed as they come (`PushCommits`).
- **Status:** the status of the other server is taken (`FollowStatus`); the status set here, e.g. by an
  operator's backend, or taken from elsewhere, goes there (`PushStatus`, `pushStatusUpdates`): after connecting
  the status it has differently, e.g. set while not connected, then every change, in order with the commits,
  so that a new EVSE arrives before its status. Nothing that came from the other server goes back.
- **Trust:** a history it starts from the other server is anchored in its `TrustAnchor` ([SPECIFICATION.md](SPECIFICATION.md),
  sections 8.6 and 10.5): the snapshot of the head comes with the attestations of the head (`attestations`), which must be
  signed in the role of the roaming network operator by signing keys of as many holders as the trust anchor and the key
  statement require, each certified by an identity key the trust anchor names, as for a proof (`VerifyHead`); a
  checkpoint it joins from must be signed so. The keys of the operator a snapshot names are public and prove nothing.
  Without a trust anchor it starts no history from the other server (fail closed), and only continues one given to it.
  Afterwards, every change set is checked by the keys in the data. The signatures of commits, checkpoints and
  attestations are the caller's to verify (`VerifyCommitSignature`, `VerifyCheckpointSignature`, `VerifyAttestation`):
  a `RoamingNetworkFollowerTrust` of the trust anchor gives all three, taking a signature in the role of the roaming
  network operator by a signing key its version certifies, by an identity key the trust anchor leads to, and follows
  the trust anchor through the versions checked (`Follow(version)`), a key statement after the other, as a holder joins
  or leaves. A trust anchor from before the holders changed is led on before the first copy: with
  `FollowKeyStatements = statements => { trust.FollowChain(statements); return trust.TrustAnchor; }` the peer asks
  the other server for its key statements and anchors the history in the trust anchor they lead to; without it, a
  trust anchor older than the keys of the head is refused. A server serving the copy replaces or removes it with `POI_API.ReplaceRoamingNetworkHistory(…)` and
  `RemoveRoamingNetworkHistory(…)`.
- **Attestations of another holder:** where several holders decide, a head is attested by as many of them
  ([SPECIFICATION.md](SPECIFICATION.md), section 8.5). A server holding keys of the operator sends the attestations it
  makes to the one it follows (`peer.AddAttestationsAsync(…)`, the action `addAttestations { attestations: [ … ] }`),
  which takes those whose signature its `POI_API.VerifyAttestation` verifies, of commits it holds, and pushes them to
  whoever follows it; without that delegate it takes none.
- **Reconnect:** a broken connection is opened again with growing delays, and it catches up.
- **No rollback:** when the other server knows none of its commits, e.g. as it compacted them away or was restored from
  an old backup, the history is replaced (`OnHistoryReplaced`) only by one joined from a checkpoint that proves its
  head and tips to be commits of that checkpoint or of one before it in its line (`commitProof`, section 10.4). Otherwise
  the peer keeps its history with its commits not pushed yet, tells why (`OnHistoryReplacementRefused`), and asks again
  with growing delays. `ResetHistoryAsync()` starts it anew from the other server regardless, discarding what the other
  server does not hold, e.g. local commits not pushed yet; never to an epoch before.
- **Options:** complete commits or announcements, following status or not, pushing commits and status or not, credentials via
  `ConfigureWebSocket`, an additional verifier of change set signatures, a verifier of commit signatures,
  the roles every commit must be signed in, limits.
- **Signing:** `SignCommitAsync(commitId, signatures)` sends the signatures of, e.g., a roaming network
  operator to the other server; every peer takes them from the `commitSignatures` topic.
- **Checkpoints:** after the commits, it takes the checkpoints of the other server it misses, checked against
  its history and signed as `RequiredCheckpointSignatureRoles` require (the roaming network operator by
  default, `VerifyCheckpointSignature`), and pushes those the other server misses (`FollowCheckpoints`,
  `PushCheckpoints`). A history it starts begins with the version of the latest checkpoint carrying the signatures
  required and signed as the trust anchor requires, or the latest one before that does, and takes the commits since
  (`JoinFromCheckpoint`); without a verifier or such a checkpoint, from the head, and its line with the first checkpoint of a commit it holds. A witness running a peer signs with `history.TryWitness(…, witness, …)`, its journal outliving every history the peer starts anew; the signature goes to the other server.
- **Attestations:** with `VerifyAttestation`, a verifier of the keys of the roaming network operator, it takes the
  attestations of the other server, so that it serves proofs of charging stations with them as well.
- **Further topics:** it subscribes to the topics `FurtherTopics` names as well, e.g. `pendingChangeSets`, each alone,
  so that one the other server does not know is left out (`OnError` says so, once). What is pushed of them it does not
  take itself: `OnNotice` tells its action and payload, verified by nobody, between the pushes it takes.
- **Price statements:** after the commits, it takes the price statements of the other server and pushes those taken
  here it misses, then every new one (`FollowPriceStatements`, `PushPriceStatements`), e.g. from a server of a charging
  station operator to the one of the roaming network operator; the price statements of a checkpoint come with it.
- **Epochs:** before catching up, it asks for the epoch of the other server. When the other server serves the next
  epoch, a history holding the final checkpoint starts it itself, one without it from the other server, anchored in the
  trust anchor as at first; the history of the epoch before stays as it is (`OnHistoryReplaced`), and the next one is kept
  in `EpochStore(number)` (`FollowEpochs`). A history in an epoch the other server has not reached yet waits for it; none
  goes back to an epoch before.

## Submodules

| Directory | What it is |
|---|---|
| `WWCP_POI2` | Shared lower layer: identifications, status values, predefined strings, energy information, transparency software |
| `WWCP_POI3` | Roaming networks with their operators, pools, stations, EVSEs, tariffs, templates, groups, offers, manufacturers, e-mobility providers, grid operators, energy meters, transparency software manufacturers and parking; change sets, history, sync |
| `old` | The earlier implementation, for reference only; not developed further |


## Open

- Finer subscription filters
- Further entities: as the use cases need them
- How long archives are kept, and erasing personal data from them
- Epochs: evidence records for old epochs, an epoch after lost keys of the RNO (section 11.6); how long the price
  statements of checkpoints are kept (section 12.6)
- Proofs: signed lists of roaming network operators and their identity keys, proofs of absence
  ([SPECIFICATION.md](SPECIFICATION.md), section 8.8)
- Cost: applying the changes of a change set, most of what a commit costs now that its ETags are made of what the
  entities keep (section 8.7)

## Tests

```bash
dotnet test WWCP_POI3_Tests/WWCP_POI3_Tests.csproj
```

## Use of generative AI

*Why this section exists: [RATIONALE.md](RATIONALE.md).*

POI3 is built by one maintainer working with an AI coding agent, Claude Code
(model Claude Opus 5.5), since 2026-10-10. Every commit the agent wrote part of
names it in a `Co-Authored-By` trailer.

**The maintainer decides what is built and how.** The requirements come from
the maintainer's work on e-mobility roaming: which data a roaming network
needs, which standards it has to map to (OCPI, DATEX II under AFIR, the
OCPP-J framing of the WebSocket API), and which parties own which data.
Where several designs would work, the agent lays out the alternatives and
what each would break, and the maintainer chooses. The choices so far are
listed below.

**The agent writes most of the text.** From these decisions, the agent
implements POI3 in short iterations: entities, change sets, signatures,
history, sync, the HTTP and WebSocket APIs, their tests, `docs/` and
`SPECIFICATION.md`. Each iteration ends with a commit the maintainer
reviews and pushes.

**Tests and the specification are the check, not the agent's word.**
Behaviour is pinned by the tests in `WWCP_POI3_Tests` and by
`SPECIFICATION.md`, and the adapters to OCPI 2.3.0 and DATEX II 3.7 have
their own tests in both directions.

**Without AI:** the data structures of `WWCP_POI2` were carried over from
[WWCP_Core](https://github.com/OpenChargingCloud/WWCP_Core), where they were
written over many years. *[Confirm: written without AI tools?]*

### Decisions

Decisions taken by the maintainer between alternatives the agent laid out:

- **2026-10-13 – POI3 has no leader.** Every server commits; the history is a
  graph of commits with deterministic merges, instead of one server ordering
  every commit (built first, in `5bfd15c`). *[Grounds needed, see "The one
  rule for every why" in RATIONALE.md]*
- **2026-10-13 – Owners sign their own data.** A change set is valid only
  when signed by the owner of everything it changes, with the owners' keys in
  the network data itself, not in an external trust configuration.
- **2026-10-14 – Grid connection points have exactly one maintainer,** not
  shared ownership. Distribution system operators are the actual source of
  contracted grid capacity and MaLo/MeLo identifiers, but few will take part
  at first, so charging station operators must keep publishing these data.
- **2026-10-14 – DATEX II: the existing model migrated to 3.7,** not a second
  model next to it, because AFIR requires DATEX II from 2026-04-14 and the
  German NAP takes the Mobilithek profile 01-00-00 only as JSON.
- **2026-10-16 – Tariff price limits as net price plus optional gross price,**
  so that OCPI's price limits are taken without rounding.
- **2026-10-29 – EV Taler, phase 1 of [concepts/EVTaler.md](concepts/EVTaler.md):**
  `paymentOptions` is an open set of names, so that `EVTaler` and the next
  option lock out no reader that does not know them (D1); the merchant and its
  exchanges are the charging station operator's `evTaler`, once for all its
  stations and in every station proof (D2); changing it needs a signing key
  that may sign `payments`, as it redirects money (D3). The name is "EV
  Taler", without "GNU" (D6).
- **2026-10-29 – A release keeps its version** (POI3-ISSUES.md S31): a new
  version is a new release, so that a certificate naming a release names the
  version that was assessed; not a certificate pinning the content of a
  release.
- **2026-10-29 – The RNO says what a conformity assessment body is notified
  for** (S32): `notifiedBodyNumber` and `notifiedFor` are the RNO's, which
  vets the body, also once it has keys; a number names one body.
- **2026-10-29 – A reader refuses a key not written as POI writes it** (D13
  of WWCPPOIConformanceTests): a timestamp in another form or `null`, a COSE
  key in CBOR that is not deterministic, as a new value written otherwise.
  Written again, it would be another text than the one hashed, and two
  readers would disagree on whether a version has its eTags. So is the
  `notifiedFor` of a conformity assessment body out of its ordinal order.
- **2026-10-29 – A reader refuses a version not written as POI writes it**,
  as WWCP_POI.TS does: read and written again, its canonical JSON is the one
  given, its `eTags` aside and its `@context` where it names none; a version
  in another form, e.g. its payment options in another order, a language in
  upper case, an empty list, `null` or a property its type does not define,
  is refused, in the words of WWCP_POI.TS ("'…' is not written as the
  content holds it: …!"). An entity read alone is not held to it.
- **2026-10-31 – Trust contexts as WWCP_POI.TS 0.1.1 has them:** a verifier
  takes a context of the identity keys an app trusts locally in place of a
  trust anchor (`RoamingNetworkTrustContext`), so that importing an anchor
  authorizes nothing; given a trust anchor, it verifies as before.
- **2026-11-01 – WWCP_POI.TS 0.1.2-dev.0 backported:** the usage
  `chargeTransparencyRecords`, the freshness of verified proofs, epochs of
  trust contexts, measurement keys, historical meter evidence, CPO document
  keys, session prices and trust transitions, in the C# style (TryX with an
  error response); the journal of observed versions not, it is the app's.
  WWCP_POI.TS refuses a commit without its json, cbor and effectiveTree
  ETags as well now, and both calculate the policy identity of a trust
  transition of canonical JSON (`TrustTransition.PolicyIdOf`).
- **2026-11-02 – Witnessed price publication of WWCP_POI.TS 8b1946b:** the
  usage `witnessPublications`, the receipts of witnesses and the policy of
  the witnesses a verifier accepted, and `publicationReceipts` and
  `witnessCandidates` in session price evidence, as WWCP_POI.TS has them.
  WWCP_POI.TS released these extensions, unchanged, as 0.2.0 (before as
  the development candidate 0.1.2-dev.0); its vectors are those of 0.2.0.
- **2026-11-10 – EV Taler, phase 3 of [concepts/EVTaler.md](concepts/EVTaler.md):**
  the backend of an operator runs at its charging station management system,
  which serves the offers itself, at the `offersURL` of its `evTaler` (D7):
  the access token of its merchant instance and the key for payments that
  signs its settlement statements stay with the operator, and OCPP 2.1 is
  there. A RoamingHub publishes `offersURL` and makes no offers. The offers
  are in an assembly of their own, `WWCP_POI3_EVTaler`, so that WWCP_POI3
  does not depend on GNU Taler.
- **2026-11-12 – EV Taler, decisions D8 and D9 of [concepts/EVTaler.md](concepts/EVTaler.md):**
  every session names the time-based one-time password its EVSE gives right
  then, in the URL of the secure dynamic QR code OCPP 2.1's
  `WebPaymentsCtrlr` makes (E1 of the security review of 2026-11-11: else an
  EVSE could be held by sessions no driver at it asked for). It is checked
  without state, current in its time slot and the ones beside it: a short
  validity time, down to 1 s, keeps one passed on from being worth much;
  taking each only once would lose the ones of requests lost to a network
  failure. A pool naming `EVTaler` names the authentication mode
  `SecureDynamicQRCode`, with its `channels`, so that an app knows where a
  session can be asked for. A session asked for without a current password
  is answered 403, missing, wrong or past alike, never 401 (D9): RFC 9110
  lets a server answer 401 only with a `WWW-Authenticate` header naming a
  challenge, an authentication scheme whose credentials go in the
  `Authorization` header, and the password is a part of the body that no
  scheme carries.

### Rejected suggestions

- *[to be filled in: what the agent suggested, why it was rejected, what
  that rests on]*

## License

Affero GPL 3.0, see `LICENSE`. Contributions under the `Contributor License Agreement.txt`.

## Funding

This Open Source project is partially funded by the [NGI Zero Commons Fund](https://nlnet.nl/commonsfund/) as part of our [EVQI project](https://nlnet.nl/project/EVQI/).

We also appreciate any additional funding and long-term support for the Chargy family, for example via [GitHub Sponsors](https://github.com/sponsors/GraphDefined), as it helps us keep the project sustainable, independent and useful for the entire e-mobility community.

<center>
  <img src="images/NGI0_tag.svg" height="30">
</center>
