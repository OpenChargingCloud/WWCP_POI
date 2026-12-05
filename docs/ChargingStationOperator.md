# ChargingStationOperator

A charging station operator (CSO, CPO) runs charging pools, charging stations and EVSEs, though it need not own
them, and publishes their locations, characteristics and prices. In POI 3 it is a **party**: it names its own
signing and identity keys and signs every change of its data itself.

It is embedded completely in its [RoamingNetwork](RoamingNetwork.md) under `chargingStationOperators`, in the
ordinal order of the identifications, and embeds completely its charging pools (with their stations and EVSEs),
its charging tariffs, its templates, groups and charging tariff offers, and its brands. The roaming network operator (RNO) adds and removes it; everything
else of it, its properties and all it embeds, the operator changes itself.

Its identification is a country code and three characters, e.g. `DE*GEF`, unique within the roaming network.
The pools, stations, EVSEs, tariffs, templates and groups it embeds, but those of energy meters, all begin with it:
`DE*GEF*P1`, `DE*GEF*S1`, `DE*GEF*TAC1`, `DE*GEF*ETHYC300`, …

| | |
|---|---|
| Class | `ChargingStationOperator` — [source](../WWCP_POI3/RoamingNetwork/ChargingStationOperator/ChargingStationOperator.cs), [serialization](../WWCP_POI3/RoamingNetwork/ChargingStationOperator/ChargingStationOperator.Serialization.cs) |
| Identification | `ChargingStationOperator_Id`, `^([A-Z]{2})\*?([A-Z0-9]{3})$`, e.g. `DE*GEF`; always written with `*` |
| Admin status | `ChargingStationOperatorAdminStatusType`, initially `Operational` |
| Status | `ChargingStationOperatorStatusType`, initially `Available` |
| Embedded in | [RoamingNetwork](RoamingNetwork.md) as `chargingStationOperators` |
| Owner | itself (a signing key; its signing keys: a signing or an identity key; its identity keys: an identity key; or, for recovery, an identity key of the RNO); added and removed by the RNO |
| HTTP | `GET ~/RNs/{RN_Id}/CSOs` (all, as `{@id, name, description}`), `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}` (`?without=chargingPools` without its charging pools, which `GET ~/RNs/{RN_Id}/CPs?operatorId={CSO_Id}` lists; `?without=` also any of `chargingTariffs`, `EVSETemplates`, `chargingStationTemplates`, `chargingPoolTemplates`, `chargingTariffTemplates`, `energyMeterTemplates`, `chargingTariffGroups`, `chargingPoolGroups`, `chargingStationGroups`, `EVSEGroups`, `energyMeterGroups`, `chargingTariffOffers`, and `parkingSpaces`, its own parking spaces, which `…/CSs/{CS_Id}/PSs` list as its charging stations name them), `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/{CTs\|EVSETs\|CSTs\|CPTs\|CTTs\|EMTs\|CTGs\|CPGs\|CSGs\|EVSEGs\|EMGs\|CTOs}` (each of them, searched and paged), and one of them below it, e.g. `…/CTs/{CT_Id}`, `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/Brands` (its [brands](Brand.md), searched and paged), `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}/Brands/{Brand_Id}` |


## Common properties

See [Common properties](README.md#common-properties).

| JSON key | Change set | Note |
|---|---|---|
| `@id` | — | |
| `name` | update | Always written: without one, the name is `{"en": "Charging Station Operator <id>"}`. It can not be removed, only changed. |
| `description` | update/remove | |
| `dataSource` | update/remove | |
| `created` | — | |
| `lastChange` | — | Set to the change set's stamp by every change of the operator's own properties and of everything it embeds: pools, stations, EVSEs, tariffs, templates, groups and offers. |
| `customData` | update/remove | |

The operator writes no `eTags`.


## Properties

| JSON key | C# property | Type | Change set | Description |
|---|---|---|---|---|
| `dataLicenses` | `DataLicenses` | `ImmutableArray<DataLicense>` | update/remove | The licenses of its data, see [Data licenses](#data-licenses); omitted when empty. |
| `address` | `Address` | `Address?` | update/remove | The address of its headquarters, see [Address and geo location](#address-and-geo-location). |
| `logos` | `Logo` | `URL?` | update/remove | Its logo, see [Logos](#logos). |
| `geoLocation` | `GeoLocation` | `GeoCoordinate?` | update/remove | Its geographical location. |
| `telephone` | `Telephone` | `PhoneNumber?` | update/remove | See [Contact](#contact). |
| `eMailAddress` | `EMailAddress` | `EMailAddress?` | update/remove | See [Contact](#contact). |
| `homepage` | `Homepage` | `URL?` | update/remove | See [Contact](#contact). |
| `hotline` | `HotlinePhoneNumber` | `PhoneNumber?` | update/remove | See [Contact](#contact). |
| `termsAndConditions` | `TermsAndConditionsURL` | `URL?` | update/remove | See [Contact](#contact). |
| `webPaymentURL` | `WebPaymentURL` | `URL?` | update/remove | The URL of its web payment page - not that in the dynamic QR code of a charging station, see [Web payment page](#web-payment-page); signed by a key that may sign `payments`. |
| `evTaler` | `EVTaler` | `EVTalerMerchant?` | update/remove | Its merchant at a GNU Taler merchant backend and the exchanges it accepts, see [EV Taler merchant](#ev-taler-merchant); signed by a key that may sign `payments`. |
| `brands` | `Brands` | `POICollection<Brand_Id, Brand>` | update/remove | The [brands](Brand.md) it is a white-label solution for, its own, embedded completely; not those of its pools, stations or EVSEs. Changed as a whole or [brand by brand](Brand.md#change-sets). |
| `signingKeys` | `SigningKeys` | `ImmutableArray<POIPublicKey>` | update | 1..n keys signing its change sets, see [Keys](#signing-and-identity-keys). |
| `identityKeys` | `IdentityKeys` | `ImmutableArray<POIPublicKey>` | update | 1..n long-term keys signing changes of its identity keys. |
| `chargingTariffs` | `ChargingTariffs` | `POICollection<ChargingTariff_Id, ChargingTariff>` | add/remove | Its [charging tariffs](#charging-tariffs). |
| `chargingPools` | `ChargingPools` | `POICollection<ChargingPool_Id, ChargingPool>` | add/remove | Its [charging pools](#charging-pools). |
| `EVSETemplates` | `EVSETemplates` | `POICollection<EVSETemplate_Id, EVSETemplate>` | add/remove | See [Templates](#templates). |
| `chargingStationTemplates` | `ChargingStationTemplates` | `POICollection<ChargingStationTemplate_Id, ChargingStationTemplate>` | add/remove | See [Templates](#templates). |
| `chargingPoolTemplates` | `ChargingPoolTemplates` | `POICollection<ChargingPoolTemplate_Id, ChargingPoolTemplate>` | add/remove | See [Templates](#templates). |
| `chargingTariffTemplates` | `ChargingTariffTemplates` | `POICollection<ChargingTariffTemplate_Id, ChargingTariffTemplate>` | add/remove | See [Templates](#templates). |
| `energyMeterTemplates` | `EnergyMeterTemplates` | `POICollection<EnergyMeterTemplate_Id, EnergyMeterTemplate>` | add/remove | Templates of the energy meters of its pools, stations and EVSEs, see [Templates](#templates). |
| `EVSEGroups` | `EVSEGroups` | `POICollection<EVSEGroup_Id, EVSEGroup>` | add/remove | See [Groups](#groups). |
| `chargingStationGroups` | `ChargingStationGroups` | `POICollection<ChargingStationGroup_Id, ChargingStationGroup>` | add/remove | See [Groups](#groups). |
| `chargingPoolGroups` | `ChargingPoolGroups` | `POICollection<ChargingPoolGroup_Id, ChargingPoolGroup>` | add/remove | See [Groups](#groups). |
| `chargingTariffGroups` | `ChargingTariffGroups` | `POICollection<ChargingTariffGroup_Id, ChargingTariffGroup>` | add/remove | See [Groups](#groups). |
| `energyMeterGroups` | `EnergyMeterGroups` | `POICollection<EnergyMeterGroup_Id, EnergyMeterGroup>` | add/remove | Groups of the energy meters of its pools, stations and EVSEs, see [Groups](#groups). |
| `chargingTariffOffers` | `ChargingTariffOffers` | `POICollection<ChargingTariffOffer_Id, ChargingTariffOffer>` | add/remove | See [Charging tariff offers](#charging-tariff-offers). |
| `parkingSpaces` | `ParkingSpaces` | `POICollection<ParkingSpace_Id, ParkingSpace>` | add/remove | The [parking spaces](ParkingSpace.md) it defines itself where no parking operator does: in no parking garage, without parking sensors or parking products; identifications unique within the network, parking operators' as well. |

Children are written only when there are any; collections in the ordinal order of their identifications.

**Derived (not serialized)**

- `ChargingStations`: the charging stations of all its pools.
- `EVSEs`: the EVSEs of all its pools.
- `EnergyMeters`: the energy meters of all its pools, their grid connection points, stations and EVSEs.
- `TryGetChargingPool`, `TryGetChargingStation`, `TryGetEVSE`, `TryGetEnergyMeter`, `TryGetChargingTariff`,
  `TryGetEVSETemplate`, `TryGetChargingStationTemplate`, `TryGetChargingPoolTemplate`, `TryGetChargingTariffTemplate`,
  `TryGetEnergyMeterTemplate`, `TryGetEVSEGroup`, `TryGetChargingStationGroup`, `TryGetChargingPoolGroup`,
  `TryGetChargingTariffGroup`, `TryGetEnergyMeterGroup`, `TryGetChargingTariffOffer`: lookups by identification, across
  all pools; `EnergyMeterGroupsOf(energyMeterId)` and the like: the groups of a member.
- No reference to its roaming network: versions share the operators they did not change, so it would be the
  wrong version for all but one of them. An operator is always reached through its roaming network.


### ToJSON and ToEmbeddedJSON

| Method | Writes |
|---|---|
| `ToEmbeddedJSON()` | The content, as the roaming network embeds it: no `@context`, `dataLicenses` complete. Change sets compare and edit this representation, `RoamingNetworkChange.Add(operator)` sends it without children, and `GET ~/RNs/{RN_Id}/CSOs/{CSO_Id}` serves it. |
| `ToCBOR(Embedded = false)` | The keys and values of `ToJSON(Embedded, ExpandDataLicenses: Expanded)`. |
| `ToJSON(Embedded = false, …)` | With its defaults: `@context` (`https://open.charging.cloud/contexts/wwcp/roamingNetwork/chargingStationOperator/v1`) unless embedded, and `dataLicenses` complete; `ExpandDataLicenses: ShowIdOnly` writes `dataLicenseIds` instead, which reads again only for well-known licenses. |

`TryParse(JSON)` reads all of them: it refuses an `@context` other than its own, ignores `roamingNetworkId`, and reads `dataLicenseIds` only
for well-known licenses. `TryParse(CBOR)` reads the CBOR map as JSON.


## Charging pools

The charging pools of the operator, `chargingPools`, each embedded completely with its charging stations, their
EVSEs and all energy meters, in the ordinal order of their identifications. A pool belongs to the operator its
identification names: `DE*GEF*P1` is one of `DE*GEF`. Pool, station and EVSE identifications are unique within the
operator, not only within their parent.

- **Add:** `RoamingNetworkChange.Add(chargingPool)`, with its stations and EVSEs, as `ChargingPool.ToJSON()` writes
  it. Its parent, if named, must be the operator. `created` is taken from the pool or else set to the change set's
  `createdAt`, `lastChange` always to `createdAt`.
- **Remove:** `RoamingNetworkChange.Remove(chargingPoolId)` removes the pool with everything it embeds; removing the
  last one removes `chargingPools`. A pool, station or EVSE a group of the operator names can not be removed.
- **Change:** `UpdateProperty`/`RemoveProperty` of the pool itself; stations are added to a pool with
  `Add(station, poolId)`.
- Signed with a signing key of the operator.

See [ChargingPool](ChargingPool.md).


## Charging tariffs

The prices of the operator, `chargingTariffs`, as in OCPI, in the ordinal order of their identifications, e.g.
`DE*GEF*TAC1`. They belong to the operator their identification names; EVSEs (`chargingTariffIds`) and templates
(`chargingTariffId`) name only tariffs of their own operator. Added with `RoamingNetworkChange.Add(chargingTariff)`,
removed with `Remove(chargingTariffId)`; a tariff an EVSE or template names can not be removed.
See [ChargingTariff](ChargingTariff.md).


## Templates

Five kinds of templates, each giving what members of this operator naming it in their `templateIds` share,
embedded completely in the ordinal order of their identifications; see
[templates and effective members](README.md#templates-and-effective-members). Added with
`RoamingNetworkChange.Add(template)`, an energy meter template with `Add(template, operatorId)`, removed with
`Remove(templateId)`; a template can not be removed while a member names it.

| JSON key | Type | Identification, e.g. | Named by | Tariff for EVSEs |
|---|---|---|---|---|
| `EVSETemplates` | [EVSETemplate](EVSETemplate.md) | `DE*GEF*ETHYC300` | EVSEs | `chargingTariffId` |
| `chargingStationTemplates` | [ChargingStationTemplate](ChargingStationTemplate.md) | `DE*GEF*STWALLBOX22` | charging stations | `chargingTariffId` |
| `chargingPoolTemplates` | [ChargingPoolTemplate](ChargingPoolTemplate.md) | `DE*GEF*PTJENA` | charging pools | `chargingTariffId` |
| `chargingTariffTemplates` | [ChargingTariffTemplate](ChargingTariffTemplate.md) | `DE*GEF*TTEUR` | charging tariffs | — |
| `energyMeterTemplates` | [EnergyMeterTemplate](EnergyMeterTemplate.md) | `acme-3000`, any text unique within the network | energy meters of its pools, stations and EVSEs | — |


## Groups

Five kinds of groups, each a list of members of this operator, embedded completely in the ordinal order of their
identifications; they give their members nothing. Groups may overlap; members must exist at the operator. Added
with `RoamingNetworkChange.Add(group)`, an energy meter group with `Add(group, operatorId)`, removed with
`Remove(groupId)`; a member can not be removed while a group of the operator names it. Groups of e-mobility
providers may name its members as well, by weak references, see [EMobilityProvider](EMobilityProvider.md).

| JSON key | Type | Identification, e.g. | Members |
|---|---|---|---|
| `EVSEGroups` | [EVSEGroup](EVSEGroup.md) | `DE*GEF*EG1` | `EVSEIds` |
| `chargingStationGroups` | [ChargingStationGroup](ChargingStationGroup.md) | `DE*GEF*SG1` | `chargingStationIds` |
| `chargingPoolGroups` | [ChargingPoolGroup](ChargingPoolGroup.md) | `DE*GEF*PG1` | `chargingPoolIds` |
| `chargingTariffGroups` | [ChargingTariffGroup](ChargingTariffGroup.md) | `DE*GEF*TG1` | `chargingTariffIds` |
| `energyMeterGroups` | [EnergyMeterGroup](EnergyMeterGroup.md) | `gef-evse-meters`, any text unique within the network | `energyMeterIds`, of its pools, stations and EVSEs |


## Charging tariff offers

`chargingTariffOffers`: other prices of the operator for a time at the EVSEs of its groups or at all its EVSEs, e.g.
promotions, in the ordinal order of their identifications; two of them must not overlap. Added with
`RoamingNetworkChange.Add(offer, operatorId)`, removed with `Remove(offerId)`; a group an offer names can not be
removed. See [ChargingTariffOffer](ChargingTariffOffer.md).


## Logos

`logos` is an array of at most one logo object; the C# model keeps a single `Logo` URL.

| JSON key | Type | Description |
|---|---|---|
| `uri` | `URL` | The URL of the logo image. Mandatory within a logo object. |

A change set updates `logos` as a whole, e.g. `[{"uri": "https://example.org/logo.svg"}]`. More than one logo, or a
logo without `uri`, is refused.


## Address and geo location

`address` (the headquarters) and `geoLocation` are written as Styx writes them embedded, without `@context`.

**Address**

| JSON key | Type | Description |
|---|---|---|
| `street` | text | Mandatory. |
| `postalCode` | text | Mandatory. |
| `city` | I18N text | Mandatory, e.g. `{"de": "Jena"}`. |
| `country` | text | Mandatory, ISO 3166-1 alpha-3, e.g. `DEU`. |
| `houseNumber` | text | |
| `floorLevel` | text | |
| `region` | text | |
| `postalCodeSub` | text | |
| `timeZone` | text | |
| `officialLanguages` | array of texts | |
| `comment` | I18N text | |
| `customData` | object | |

**Geo location**

| JSON key | Type | Description |
|---|---|---|
| `lat` | number | Latitude. |
| `lng` | number | Longitude. |
| `alt` | number | Altitude, optional. |
| `projection` | text | Only when not WGS84. |


## Signing and identity keys

The operator is a party (`IPOIParty`): it names the public keys its change sets are checked against.

| JSON key | Description |
|---|---|
| `signingKeys` | 1..n keys signing the change sets of its data, e.g. secp256r1. |
| `identityKeys` | 1..n long-term keys signing changes of its identity keys, and of its signing keys when none of them can sign any more, e.g. secp521r1. |

Each key:

| JSON key | Type | Description |
|---|---|---|
| `@id` | text | The SHA-256 COSE key thumbprint (RFC 9679) of the key, 64 lowercase hex digits; checked when read. |
| `key` | text | Canonical Base64 of the deterministic CBOR of the public COSE key; private parts are refused. |
| `notBefore` | timestamp | Optional: valid from. |
| `notAfter` | timestamp | Optional: valid until; not before `notBefore`. |
| `usages` | array of texts | Optional, signing keys only: what it may sign, `infrastructure` (pools, stations, EVSEs, templates and groups), `tariffs` (tariffs, their templates and groups, offers), `priceStatements`, `statusStatements`, `payments` (its `evTaler` merchant, the `webPaymentURL` of it, its pools, stations and their templates, and its settlement statements of EV Taler sessions) and `party` (its other own properties, rotating its signing keys); everything without. In their ordinal order; unknown ones are refused. |

- Both arrays are in the ordinal order of the key identifications, a key at most once, and no key both a signing
  and an identity key. An array is written only when it is not empty.
- A key signs only a change set whose `createdAt` lies within its validity, and only in the version the change set
  is applied to; a signing key naming `usages` only changes of what they name, e.g. one key for the pools and another
  for the tariffs.
- **Add:** the RNO adds the operator with at least one key of each kind and without charging pools, tariffs,
  templates, groups or offers: those are the operator's own to add. Each of its identity keys signs the change set
  as well, as the proof that the operator holds it (SPECIFICATION.md, section 4.1): the operator makes the change
  set, signs it and hands it to the RNO, whose holders sign it then. `RoamingNetworkChange.Add(operator)` leaves the
  children out; `RoamingNetworkChange.AddChildren(operator)` gives the changes adding them, tariffs and templates first, groups
  and offers last, for a
  change set the operator signs once it is a member.
- **Remove:** the RNO removes the operator with its pools, stations, EVSEs, tariffs, templates, groups and offers, with one of its
  signing keys and without the operator's signature: the RNO decides who is a member of the roaming network.
  The history keeps the versions before.
- **Change:** `signingKeys` are rotated with a signature by one of the operator's current signing keys or, when none
  of them can sign any more, one of its identity keys; `identityKeys` only with one of its identity keys, and every new
  one signs it as well, as its proof. For recovery,
  an identity key of the RNO changes both. Never removed or emptied: at least one key of each kind stays.

See [SPECIFICATION.md, 4.1](../SPECIFICATION.md#41-keys-and-owners).


## EV Taler merchant

`evTaler` (`EVTalerMerchant`, [source](../WWCP_POI3/DataStructures/EVTalerMerchant.cs)): the operator's instance at a
[GNU Taler](https://taler.net) merchant backend and the exchanges whose coins it accepts, so that its charging pools
may name the payment option `EVTaler` ([ChargingPool](ChargingPool.md#ev-taler), [concepts/EVTaler.md](../concepts/EVTaler.md)).
It is one of the operator's own properties, no child array: every proof of a charging station gives it completely,
and an app holding one knows, checked against the trust anchor it pinned, which merchant may take money for the
station. Whoever changes it redirects the payments of every station of the operator, so a change of it is signed by
a signing key that may sign `payments`, which signs nothing else of the operator. Changed as a whole.

| JSON key | Type | Description |
|---|---|---|
| `merchantBaseURL` | URL | The base URL of its instance at the merchant backend: HTTPS, without user, query and fragment, ending in `/`; the `merchant_base_url` of its contract terms. |
| `merchantPublicKey` | text | The public key of that instance as GNU Taler writes it: 52 characters of Crockford's Base32 in upper case, the last 4 bits zero; every contract of a step is signed with it (`merchant_pub`). |
| `exchanges` | array | 1..n exchanges it accepts, in the ordinal order of their `masterPublicKey`, each once. |
| `offersURL` | URL | Optional: where drivers ask for offers, the POI_API base of the roaming network at the server that makes them for the operator, e.g. `https://poi.gef.example/RNs/QA/`; HTTPS, as `merchantBaseURL`. Left out when not given, so that a merchant without it is written as before. |

An exchange (`EVTalerExchange`):

| JSON key | Type | Description |
|---|---|---|
| `masterPublicKey` | text | Its master public key, as GNU Taler writes it: what identifies it. |
| `baseURL` | URL | Its base URL, as `merchantBaseURL`. |
| `currency` | text | The ISO 4217 code of its coins, as the `currency` of a charging tariff; `XXX` is refused. |
| `name` | I18N text | Its name as drivers see it, mandatory: `PaymentOptionName` makes `EV Taler (<name>, <currency>)` of it, in the languages of the name. |

```json
"evTaler": {
  "merchantBaseURL":   "https://taler.gef.example/instances/de-gef/",
  "merchantPublicKey": "ESMBKNR5CMZPAYH9AD0QNKCPYSJSE0EN5MH4FMPKN683R63HMD3G",
  "exchanges": [
    { "masterPublicKey": "F80MFRG8HVH6R9CQ47KRFQSJP3T6DBJ4K1D9B703RJY3Z39TBMJ0",
      "baseURL": "https://exchange.example.eu/", "currency": "EUR", "name": { "en": "Example Exchange" } }
  ]
}
```

- **Its pools:** a charging pool or charging pool template of the operator naming `EVTaler` needs `evTaler`; checked
  when the operator is made and after the last change of a change set, so that one change set may add both in either
  order, and remove `evTaler` only with the last `EVTaler`.
- **At an EVSE:** `TryGetEVTalerTariff(EVSEId, out tariff)` gives the tariff a step is priced by: of the tariffs that
  apply to the EVSE, the one of the type `AD_HOC_PAYMENT`, else the one without a type, when it names no `paymentMeans`
  or `EV_TALER` among them, and its pool, as it is at runtime, names `EVTaler`. `EVTalerExchangesAt(EVSEId)` gives the
  exchanges in its currency.
- **Not checked:** whether the exchanges know the operator (their know-your-customer checks), and whether the merchant
  backend's configuration names the same exchanges: the app checks the contract terms of every offer.
- **Offers:** an app asks the server at `offersURL` for a session at an EVSE, `POST {offersURL}EVSEs/{EVSE_Id}/evTaler/sessions`,
  and gets the steps of it as offers ([concepts/EVTaler.md](../concepts/EVTaler.md#6-asking-for-offers-over-poi_api)). The
  server is the operator's, with the backend that makes the orders at its merchant instance and starts charging at its
  charging station management system (`WWCP_POI3_EVTaler`).
- OCPI and DATEX II know no GNU Taler: `evTaler` is not published to them.


## Data licenses

`dataLicenses`: the licenses of the operator's data, complete and in the ordinal order of their identifications,
each at most once.

| JSON key | Type | Description |
|---|---|---|
| `@id` | text | The identification, e.g. `CC BY 4.0`, `ODbL`, `dl-de/by-2-0`. |
| `description` | I18N text | Optional. |
| `URLs` | array of texts | Optional, in ordinal order. |

When read, `dataLicenseIds` may instead name well-known licenses by their identification alone: `None`, `PDDL`,
`ODC-By`, `ODbL`, `dl-de/by-2-0`, `dl-de/zero-2-0`, `GeoLizenz_V1.3`, `CC BY 4.0`, `CC BY-SA 4.0`, `CC BY-ND 4.0`,
`CC BY-NC 4.0`, `CC BY-NC-SA 4.0`, `CC BY-NC-ND 4.0`. Any other identification must be given completely. A change
set updates `dataLicenses` as a whole, or [element by element](README.md#element-changes); removing it, or updating it to `[]`, leaves no
`dataLicenses`.


## Contact

| JSON key | C# property | Type | Description |
|---|---|---|---|
| `telephone` | `Telephone` | `PhoneNumber?` | The telephone number of its (sales) office. |
| `eMailAddress` | `EMailAddress` | `EMailAddress?` | The e-mail address of its (sales) office, also with a name: `"Example Office <info@example.org>"`. |
| `homepage` | `Homepage` | `URL?` | Its homepage. |
| `hotline` | `HotlinePhoneNumber` | `PhoneNumber?` | The telephone number of its hotline for drivers. |
| `termsAndConditions` | `TermsAndConditionsURL` | `URL?` | The URL of its terms and conditions for charging. |

All are JSON texts; a value that is no text or can not be parsed is refused.


## Web payment page

`webPaymentURL` (`WebPaymentURL`, `URL?`): the URL of the operator's web payment page - where an EV driver pays for
a charging session ad hoc, without a contract with an e-mobility provider, and starts it. It is part of the static
data, so an app finds it before the driver stands in front of a charging station, e.g. from a map. A
[charging pool](ChargingPool.md) and a [charging station](ChargingStation.md) may have their own, and their
[templates](ChargingPoolTemplate.md) may give one: for a charging station, its own comes first, then that of its pool,
then the operator's. A JSON text; one that is no URL is refused.

**Not to be confused with the URL in the dynamic QR code of a charging station.** That one - as OCPP 2.1's
`WebPaymentsCtrlr` makes it from a URL template and a shared secret - is of one EVSE, carries a time-based one-time
password and changes every few minutes: it shows that whoever reads it stands in front of that EVSE, and it is never
part of these static data. `webPaymentURL` shows nothing of the kind; the page it leads to learns the EVSE some other
way. Both may lead to the same page.

What the page offers - paying, starting a session, its live link, stopping it, disputing it - is the operator's;
WWCP_POI says only where it is. Whoever changes it redirects payments, as with the [EV Taler merchant](#ev-taler-merchant):
a change of it - of the operator, a pool, a station or their templates - is signed by a key that may sign `payments`,
and adding a pool, a station or a template with one by a key that may sign both `infrastructure` and `payments`, a pool
with a station that has one as well. A station moved to another template, or whose own is removed, takes the one of
its template, pool or operator, signed so as well.


## Runtime status

See [Runtime status](README.md#runtime-status). The operator has an admin status and a status, no energy status;
both initially as of its creation. It does not aggregate the status of its pools.

| | Type | Initial | Predefined values |
|---|---|---|---|
| Admin status | `ChargingStationOperatorAdminStatusType` | `Operational` | `unknown`, `unspecified`, `planned`, `inDeployment`, `operational`, `internalUse`, `outOfService` |
| Status | `ChargingStationOperatorStatusType` | `Available` | `unknown`, `unspecified`, `offline`, `inDeployment`, `available`, `error` |

Events: `OnAdminStatusChanged`, `OnStatusChanged`, with the old and new timestamped status. `OnDataChanged` exists
but is not raised: the operator is immutable.

In a history, `history.RuntimeStatus` sets and reads them as entity type `ChargingStationOperator`. A change set takes
the runtime status and internal data of the operator and of everything it embeds along (`ShareRuntimeOfAll`).


## Validation

- **Identification:** a valid `ChargingStationOperator_Id`, unique within the roaming network.
- **Keys:** no key twice, none both a signing and an identity key, each `@id` its thumbprint, no private parts,
  `notBefore` not after `notAfter`; added with at least one of each kind, and keeping at least one of each.
- **Data licenses:** no null entry, none twice; `dataLicenseIds` only of well-known licenses.
- **Logos:** an array of at most one object with `uri`.
- **EV Taler merchant:** as described in [EV Taler merchant](#ev-taler-merchant); a pool or pool template naming
  `EVTaler` only with it.
- **Children:** given completely: `chargingPoolIds`, `chargingTariffIds`, `EVSEGroupIds`, `chargingStationGroupIds`,
  `chargingPoolGroupIds`, `chargingTariffGroupIds` and `energyMeterGroupIds`, and those of templates and offers, are
  refused. No null entries.
- **Brands:** complete, each `@id` once; `brandIds` is refused. See [Brand](Brand.md#validation).
- **Belonging:** every pool, tariff, template and group but those of energy meters names this operator in its identification.
- **Uniqueness within the operator:** pools, stations, EVSEs, energy meters, tariffs and each kind of template; groups
  and offers within the roaming network.
- **References within the operator:** every `chargingTariffIds` of an EVSE, `templateIds` of a member, member of a
  group, `chargingTariffId` of a template and group of an offer exists at it; its templates make no member invalid, and
  its offers do not overlap.
- **References within the network** (when the network is built or a change set applied): station manufacturers,
  grid operators of grid connection points,
  energy meter manufacturers, transparency software and certificates, parking spaces of stations; energy meters
  unique within the network.
- **Change sets:** `UpdateProperty`/`RemoveProperty` only of the properties marked above; `name` can not be removed;
  `Add` by the RNO with both kinds of keys and no children; `Remove` by the RNO. After every change the operator is
  read again with `TryParse`, so all rules above hold for the result.


## Example

`ToEmbeddedJSON()` of an operator with one brand, one pool, one tariff, one pool template and one pool group; the key values are
abbreviated, real ones are 64 hex digits and the full Base64 of a COSE key.

```json
{
  "@id": "DE*GEF",
  "name": { "en": "GraphDefined", "de": "GraphDefined" },
  "description": { "en": "Charging in Jena" },
  "dataSource": "import-2026-10",
  "dataLicenses": [
    {
      "@id": "CC BY 4.0",
      "description": { "en": "Creative Commons Attribution 4.0 International" },
      "URLs": [ "http://creativecommons.org/licenses/by/4.0/", "http://creativecommons.org/licenses/by/4.0/legalcode" ]
    }
  ],
  "address": {
    "street": "Tatzendpromenade",
    "postalCode": "07745",
    "city": { "de": "Jena" },
    "country": "DEU",
    "houseNumber": "2"
  },
  "logos": [ { "uri": "https://example.org/gef/logo.svg" } ],
  "geoLocation": { "lat": 50.9175, "lng": 11.5734 },
  "telephone": "+49 3641 1234567",
  "eMailAddress": "info@example.org",
  "homepage": "https://example.org",
  "hotline": "+49 3641 7654321",
  "termsAndConditions": "https://example.org/terms",
  "brands": [
    { "@id": "white-charge", "name": { "en": "White Charge" }, "homepage": "https://white.example" }
  ],
  "chargingTariffs": [
    { "@id": "DE*GEF*TAC1", "currency": "EUR",
      "elements": [ { "priceComponents": [ { "type": "ENERGY", "price": 0.49, "stepSize": 1 } ] } ],
      "created": "2026-01-01T00:00:00.000Z", "lastChange": "2026-01-01T00:00:00.000Z" }
  ],
  "chargingPools": [
    { "@id": "DE*GEF*P1", "name": { "en": "Jena Paradies" }, "templateIds": [ "DE*GEF*PTJENA" ],
      "created": "2026-01-01T00:00:00.000Z", "lastChange": "2026-01-01T00:00:00.000Z" }
  ],
  "chargingPoolTemplates": [
    { "@id": "DE*GEF*PTJENA", "chargingTariffId": "DE*GEF*TAC1", "hotline": "+49 3641 7654321",
      "created": "2026-01-01T00:00:00.000Z", "lastChange": "2026-01-01T00:00:00.000Z" }
  ],
  "chargingPoolGroups": [
    { "@id": "DE*GEF*PGJENA", "chargingPoolIds": [ "DE*GEF*P1" ],
      "created": "2026-01-01T00:00:00.000Z", "lastChange": "2026-01-01T00:00:00.000Z" }
  ],
  "signingKeys":  [ { "@id": "5b1c…", "key": "pQECIAEh…" } ],
  "identityKeys": [ { "@id": "e07a…", "key": "pQECIAMh…", "notAfter": "2031-01-01T00:00:00.000Z" } ],
  "created": "2026-01-01T00:00:00.000Z",
  "lastChange": "2026-10-12T12:00:00.000Z"
}
```
