# EV Taler: paying for charging with GNU Taler, step by step

*Concept paper, draft of 2026-10-28, revised on 2026-11-05, 2026-11-10, 2026-11-11 and 2026-11-12. It proposes what
WWCP_POI would carry and check when charging is paid with [GNU Taler](https://taler.net). Phase 1, the content of
section 4, is implemented since 2026-10-29, phase 2, the steps and the evidence of sections 5 and 7, since 2026-11-05,
phase 3, the offers of section 6 and the backend of an operator, since 2026-11-10 (`WWCP_POI3_EVTaler`), decision D8
of 2026-11-12, every session naming the dynamic one-time password its EVSE gives right then, since 2026-11-12; what
runs at the charging station management system with OCPP 2.1 (5.6) is not built yet. All decisions of
[section 10](#10-decisions-needed) are taken, the last one D10 of 2026-11-13: the URL of the dynamic code leads to a
web payment page of the charging station management system (5.6), not built yet either.*

**In short.** A charging station operator that accepts GNU Taler says so in its WWCP_POI data, signed like
everything else it owns: `EVTaler` among the payment options of its charging pools, and, once for the operator,
its merchant at a hosted GNU Taler merchant backend and the exchanges it accepts. On request, a driver's app at an
EVSE, naming the one-time password the EVSE gives right then (OCPP 2.1's dynamic QR code), gets real GNU Taler
offers for it: one order per **step**, e.g. "the next 5 kWh at 0.65 €/kWh". Each step
is paid before it is delivered, the next one is offered before the credit runs out, and at the end the session
costs what the operator's tariff says: whatever was paid beyond that is refunded. Every order names the EVSE, the
tariff and the signed price statement it is priced by, so that the app can check it against the station proof
and keep the evidence. WWCP_POI runs no exchange, no merchant backend and no wallet: GNU Taler provides those as
services.


## 1. GNU Taler in brief

GNU Taler is a payment system for existing currencies with digital coins. Payers stay anonymous; payees are known
and their income is taxable.

| Part | What it does | Who runs it in this concept |
|---|---|---|
| **Wallet** | Withdraws coins from an exchange, pays merchants with them, receives refunds. Before it pays, it checks the merchant's signature over the contract terms. | The driver: a GNU Taler wallet (Android, iOS, browser), or an app embedding its core. |
| **Exchange** | Issues coins for money paid into its escrow account (with blind signatures, so that it can not tell later which coin it gave to whom), takes the coins merchants deposit, and wires them the money, aggregated. | A regulated payment service provider, as a service. |
| **Merchant backend** | Makes orders, signs their contract terms, takes payments, grants refunds, talks to the exchanges. One backend hosts many merchants, one **instance** each. | A hosting provider, as a service. The charging station operator has an instance there. |
| **Auditor** | Checks that the exchange holds what it issued. | Part of the exchange's regulation. |

**An exchange is not a central bank.** It creates no money and has no monetary policy: it issues e-money for a
currency that exists, such as EUR or CHF, against what was paid into its escrow account, and it needs a licence for
that (an e-money licence in the EU). It is closer to the issuer of electronic vouchers for that currency, which
merchants redeem at par. What matters here: coins of one exchange can only be spent where the merchant accepts that
exchange, and a merchant names the exchanges it accepts in every contract. An exchange is identified by its **master
public key**; its base URL may change. So "EV Taler" alone does not tell drivers whether their coins are good at a
station. Which exchanges the station's operator accepts does (section 4).

What this paper takes from the [merchant API](https://docs.taler.net/core/api-merchant.html):

- `POST /private/orders` at an instance makes an order and returns its `order_id` and, unless `create_token` is
  false, a claim `token`. `refund_delay` sets the refund deadline after the payment deadline.
- The wallet claims the order with the token and a nonce of its own, `POST /orders/{order_id}/claim`, and gets the
  contract terms with the merchant's signature. Another wallet claiming the same order is refused (409).
- The contract terms have, among others, `summary`, `products`, `amount`, `max_fee` (the deposit fees the merchant
  bears), `pay_deadline`, `refund_deadline`, `wire_transfer_deadline`, `merchant_pub`, `merchant_base_url`,
  `exchanges` (each with its master public key), `auto_refund`, `fulfillment_url`, and `extra`: an object of the
  merchant's own, which the merchant's signature covers as every other field.
- `GET /private/orders/{order_id}?timeout_ms=…` waits for the payment (long polling) and tells `unpaid`, `claimed`
  or `paid`. Webhooks tell `order_created`, `pay`, `refund` and `order_settled`.
- `POST /private/orders/{order_id}/refund` grants a refund, never more than was paid, until the refund deadline,
  and never for an order made without a refund delay. With `auto_refund` the wallet looks for refunds by itself
  for that long.
- An instance's access tokens carry permissions, e.g. `orders-write` and `orders-refund`, so that a backend making
  offers needs no administrative access.

**Hosted today.** Taler Operations AG (Biel) runs an exchange for the Swiss franc, and lets merchants set up their
own instance at `my.taler-ops.ch` without running a server. For the euro, a subsidiary of Taler Systems SA in Bochum
is to run an exchange once BaFin grants it an e-money licence (announced on 2026-10-22, after GLS Bank withdrew from
the earlier plan in January 2026). Check both before relying on them.

**Not available yet:** a wallet paying without asking. As far as published, the wallet asks its user to confirm
every payment; an "auto-pay" flag has only been proposed in a Taler design document. This decides how small a step
can be in practice (5.1).


## 2. Why

- **Ad hoc, without an account.** The driver pays from a wallet they already have: no registration, no app per
  operator, no contract with an e-mobility provider, no card terminal at the charger.
- **Nothing personal.** The operator learns no name, no card number, no account: there is nothing personal to
  protect, keep or erase. Payments of one session belong together, those of different sessions do not.
- **Piece by piece.** The driver pays for what is delivered, step by step, instead of a card blocking a large
  amount for hours or days. Either side risks at most one step (5.1).
- **Evidence.** Signed contracts meet signed data: the operator's merchant key, its prices (SPECIFICATION.md,
  section 12) and the measurement keys of its meters are signed in WWCP_POI. A driver can show what was offered,
  paid, delivered and refunded without the operator's word, as [example A10](../examples/exampleA10.md) does for
  the price.
- **No fake QR codes.** A sticker over the charger's QR code, sending payments to someone else, is caught: the app
  checks the merchant of every offer against the operator's signed data (section 7).

It adds a means of payment; it replaces none. Whether it counts as one of the means the AFIR requires for ad hoc
charging (Regulation (EU) 2023/1804, Article 5) is a legal question this paper does not answer.


## 3. Scope

| Concern | Who |
|---|---|
| Coins, escrow, auditing, wiring money to operators | GNU Taler: an exchange, as a service |
| Orders, contract terms, payments, refunds | GNU Taler: the operator's instance at a hosted merchant backend |
| Paying | GNU Taler: the driver's wallet |
| Where EV Taler is accepted, by which merchant, with which exchanges | **WWCP_POI**: content (section 4) |
| The price of a step | **WWCP_POI** holds the tariffs and price statements; the operator's backend makes the orders; the app checks them (section 5) |
| Asking for offers, getting the next one, the settlement | **WWCP_POI**: POI_API, relaying to the operator's backend (section 6) |
| Evidence | **WWCP_POI**: station proofs, price statements, settlement statements; the wallet: contracts and payments (section 7) |
| Starting, limiting and stopping charging, signed meter values | The operator's charging station management system (OCPP 2.1, section 5.6), outside WWCP_POI |

WWCP_POI keeps its rule: it describes tariffs, it does not calculate prices. The operator's backend makes the
orders; WWCP_POI says what they must agree with, and lets everybody check that they do.


## 4. In the content

### 4.1 The payment option `EVTaler`

`paymentOptions` of charging pools and their templates is an enumeration (`PaymentOptions` of WWCP_POI2, today
`Free`, `Contract`, `Direct`, `Cash`, `CreditCard`, `DebitCard`, `PrepaidCard`, `SMS`), of which only the names are
read. A new name **`EVTaler`** says: the EVSEs of the pool can be paid for with EV Taler, step by step, with the
exchanges its operator names in `evTaler` (4.2). A pool naming it while its operator has no `evTaler` is invalid,
and a change set making it so is refused. Templates give it as they give every payment option (they are united). As
every session names the one-time password its EVSE gives right then (decision D8, 5.6), a pool naming `EVTaler`, as it
is at runtime, also names the authentication mode `SecureDynamicQRCode`, with the channels its stations give the URL
of the code over, e.g. `{ "type": "SecureDynamicQRCode", "channels": [ "Display" ] }`: so an app knows where a session
can be asked for, and does not fail at a station with a static sticker.

**"EV Taler (provider)".** Drivers should see which exchange a station takes, e.g.
`EV Taler (Example Exchange, EUR)`. Apps write that line from the data, one per exchange the operator accepts in
the currency of the EVSE's tariff. It is not a name in `paymentOptions` itself:

- a text per exchange would turn the enumeration into an open set nobody can check;
- names of exchanges are neither unique nor stable, while a wallet knows its exchanges by their master public keys,
  as the contract terms name them;
- which exchanges are accepted is decided by the merchant, i.e. the operator: once in `evTaler`, not again at each of
  thousands of pools, which could then disagree.

**Compatibility.** As only the names of the enumeration were read, a server that does not know `EVTaler` refuses
every version naming it. All servers of a network therefore take the new name before an operator uses it. Since
2026-10-29 `paymentOptions` is an open set, as `facilities` is (the predefined names, others read as given, compared
without case), which spares the next payment option this (decision D1).

### 4.2 The operator's merchant: `evTaler`

A new property of the charging station operator, `evTaler` (C# `EVTaler`, an `EVTalerMerchant?`), changed by its
change sets as a whole (update/remove):

| JSON key | Type | Description |
|---|---|---|
| `merchantBaseURL` | URL | The base URL of its instance at the merchant backend, HTTPS, ending in `/`: the `merchant_base_url` of its contract terms. |
| `merchantPublicKey` | text | The public key of that instance, as Taler writes it: the `merchant_pub` every contract of a step is signed with. |
| `exchanges` | array | 1..n exchanges it accepts, ordered by `masterPublicKey`, each once, see below. |
| `offersURL` | URL | Optional: where drivers ask for offers, the POI_API base of the roaming network at the server that makes them for the operator (section 6); HTTPS, ending in `/`. Since phase 3; left out when not given, so that a merchant without it is written as before. |

An exchange:

| JSON key | Type | Description |
|---|---|---|
| `masterPublicKey` | text | Its master public key, as Taler writes it. |
| `baseURL` | URL | Its base URL, HTTPS, ending in `/`. |
| `currency` | text | The ISO 4217 code of its coins, as a tariff's `currency`: e.g. `EUR`, `CHF`. |
| `name` | I18N text | Its name, as drivers see it: the "provider" of "EV Taler (provider)". |

```json
"evTaler": {
  "merchantBaseURL":   "https://taler.gef.example/instances/de-gef/",
  "merchantPublicKey": "<the instance's public key, as Taler writes it>",
  "exchanges": [
    { "masterPublicKey": "<the exchange's master public key>",
      "baseURL":         "https://exchange.example.eu/",
      "currency":        "EUR",
      "name":            { "en": "Example Exchange" } }
  ],
  "offersURL": "https://poi.gef.example/RNs/QA/"
}
```

`evTaler` is one of the operator's own properties, not a child array (SPECIFICATION.md, 8.2): every proof of a
charging station gives it completely, with the operator's keys. An app holding a station proof (8.4) therefore
knows, offline and checked against the trust anchor it pinned, which merchant may take money for that station.

The operator names only exchanges whose know-your-customer checks it has passed (the merchant backend tells this
per exchange, `GET /private/kyc`): coins of another exchange would be refused when deposited. WWCP_POI does not
check it.

### 4.3 The tariff a step is priced by

The **EV Taler tariff** of an EVSE is its effective charging tariff (`chargingTariffIds`, SPECIFICATION.md, 9.2) of
the type `AD_HOC_PAYMENT`, or else the one without `tariffType`, with the elements of the current price statement of
the EVSE where there is one (12.4); that one, when it names no `paymentMeans` or **`EV_TALER`** among them, a new
predefined name (the set is open: others are read as given). A tariff of another type is never the EV Taler tariff:
where the ad hoc tariff takes only cards, the EVSE offers no EV Taler. Nor does an EVSE without an EV Taler tariff,
whatever its pool says. Its steps are paid with the exchanges of the tariff's currency (`TryGetEVTalerTariff`,
`EVTalerExchangesAt`).

### 4.4 Signing: the usage `payments`

Whoever changes `merchantPublicKey` redirects the payments of every station of the operator. A new signing-key usage
(SPECIFICATION.md, 4.1) **`payments`** signs `evTaler` and the operator's settlement statements (5.4), so that an
operator can keep that key apart, e.g. offline, as it may keep its `priceStatements` key apart. A reader refuses
usages it does not know, so this comes with a version of the specification (decision D3).

### 4.5 Publishers

OCPI 2.3.0 and DATEX II 3.7 know no GNU Taler: `EVTaler` and `evTaler` are not published to them (the DATEX II
publisher writes only cash, credit and debit cards today). Drivers learn of EV Taler from POI_API.


## 5. Steps: paying piece by piece

### 5.1 Prepaid steps, settled per session

A session paid with EV Taler is a chain of orders at the operator's instance, its **steps**, each paid before what
it covers is delivered:

- **Step 1** when charging is to begin. **Step n + 1** is offered when the credit of the steps paid is about to run
  out, e.g. at 80 % of it. Charging never goes beyond the credit paid: the operator's backend limits the session to
  it with OCPP 2.1's transaction limits, set when the transaction starts and raised with every step paid (5.6), and
  it ends the session when a step is not paid by its deadline.
- **A step covers** a quantity of the dimension the tariff is priced in: kWh in the usual case ("the next 5 kWh"),
  minutes for a tariff priced by time. Its amount is that quantity at the tariff's price; step 1 also carries the
  flat fee and the reserve (5.5).
- **Steps are advance payments.** The session costs what the tariff says for the whole session, by the signed meter
  values at its start and end, without which there is no settlement (5.4): one price per session from calibrated
  measurements, as metrology law expects, with its
  minimum and maximum price and its time components. The settlement (5.4) refunds what was paid beyond that. A
  step's amount therefore need not be exact where the tariff prices more than one dimension: it is an estimate on
  the safe side.
- **All steps of a session are priced alike:** by the tariff and the price statement valid when the session began,
  which every step names (5.2).

The driver chooses the step size, within what the operator allows, and may set a cap for the whole session. The
choice is a trade-off:

| Step size | Confirmations today | Deposit fees | What the driver risks |
|---|---|---|---|
| 1 kWh | one per kWh | one deposit per step | at most 1 kWh paid and not delivered, until refunded |
| 5 kWh | a few per session | fewer | at most 5 kWh |
| the whole session, e.g. 40 kWh | one | one | the whole amount, until refunded |

One large step with a refund at the end is what today's wallets handle well, with a single confirmation. Small steps
keep both sides' risk small: an operator that delivers nothing gets one step, a driver who stops paying gets no more
than paid for. They need a wallet that pays the steps of a session the driver accepted without asking again, which is
for the Taler developers (open point 1).

### 5.2 What an order carries

The operator's backend makes every step with `POST /private/orders` at its instance. The order:

- `summary`: e.g. `Charging at DE*GEF*E1*1, step 3: 5 kWh`, also in the languages of the pool.
- `products`: the step as one line, its quantity and unit (e.g. 5 kWh) and its unit price, VAT as the line's tax;
  in step 1 the flat fee and the reserve as lines of their own.
- `amount`: their sum, in the currency of the EV Taler tariff.
- `exchanges`: those of `evTaler` in that currency. The backend writes them from its configuration, which therefore
  must agree with `evTaler`; the app checks that it does.
- `pay_deadline`: for step 1 short, e.g. 2 minutes, as the driver stands at the charger; for a later step when the
  credit runs out, plus a grace of e.g. 60 seconds.
- `refund_delay`: never 0, so that the refund deadline is after the latest end of the session plus the time the
  settlement takes; `auto_refund` as long, so that the wallet picks the refund up by itself. Contract terms naming as
  `timestamp`, `pay_deadline` or `refund_deadline` a `t_s` after the year 9999, above 253402300799, are refused.
- `extra`: `{"wwcp": …}`, the step in WWCP terms, signed by the merchant with the rest of the contract:

```json
"extra": {
  "wwcp": {
    "@context":         "https://open.charging.cloud/contexts/wwcp/roamingNetwork/evTalerStep/v1",
    "roamingNetworkId": "QA",
    "EVSEId":           "DE*GEF*E1*1",
    "sessionId":        "kq3Vd0sY0f9hJ2bW8Qm1tA",
    "step":             3,
    "previousOrderId":  "2026.301-03ABCDEF1",
    "chargingTariffId": "DE*GEF*T_DC",
    "priceStatement":   "<digest of the price statement, SPECIFICATION.md 12.1>",
    "covers":           { "from": "10", "to": "15", "unit": "kWh" },
    "startMeterValue":  { "signedMeterData": "<Base64, e.g. of OCMF>", "signingMethod": "ECDSA-secp256r1-SHA256",
                          "encodingMethod":  "OCMF" }
  }
}
```

| JSON key | Description |
|---|---|
| `@context` | The context of a step, versioned as every WWCP context. |
| `roamingNetworkId`, `EVSEId` | Where, as the roaming network writes them. |
| `sessionId` | The session at the offers server (section 6): 128 random bits, base64url. Not Taler's `session_id` of an order. |
| `step` | 1, 2, … |
| `previousOrderId` | The `order_id` of the step before; absent in step 1. The steps of a session are a chain. |
| `chargingTariffId` | The EV Taler tariff (4.3). |
| `priceStatement` | The digest of the price statement whose elements price the session; absent when the tariff's own elements do. |
| `covers` | What the step pays for, counted from the start of the session: from, to, unit. |
| `startMeterValue` | From step 2 on: the signed meter value at the start of the session, as the station sent it with OCPP 2.1 (5.6): `signedMeterData`, `encodingMethod`, and `signingMethod` and `publicKey` where it sends them; `publicKey` is the Base64 of the DER of a SubjectPublicKeyInfo, or, as OCPP stations send it after the application note of the Open Charge Alliance, of the text `oca:base16:asn1:` followed by that DER in Base16, and it is kept as sent. Step 2 is offered only once the station gave it, and with the merchant's signature over the contract terms the operator stands by it in every step paid after it (5.4). |

### 5.3 The flow

```mermaid
sequenceDiagram
    participant App as Driver's app
    participant W as Taler wallet
    participant P as POI server (offersURL)
    participant B as Operator's backend (CSMS)
    participant M as Merchant backend (hosted)
    participant X as Exchange (hosted)
    participant S as Charging station
    App->>P: station proof, price statements (8.4, 12.4)
    S-->>App: dynamic QR code, BLE or NFC: a URL with the TOTP of the EVSE (5.6)
    App->>P: POST …/EVSEs/DE*GEF*E1*1/evTaler/sessions, naming the TOTP
    P->>B: the TOTP of the EVSE?
    B-->>P: valid, by the shared secret of the EVSE (5.6)
    P->>B: start: EVSE, exchange, step size, cap
    B->>M: POST /private/orders (step 1)
    M-->>B: order_id, claim token
    B-->>P: offer of step 1 (taler://pay/…)
    P-->>App: sessionId, secret, offer
    App->>W: taler://pay/…
    W->>M: claim, contract terms with the merchant's signature
    W->>M: pay
    M->>X: deposit
    M-->>B: paid (webhook or long polling)
    B->>S: OCPP 2.1 RequestStartTransaction, transactionLimit of step 1 (5.6)
    S-->>B: TransactionEvent Started, signed start meter value (Transaction.Begin)
    B-->>P: events: paid, meterValue (the signed start value)
    P-->>App: events (long polling)
    Note over App: checks the start value with a measurement key of the station proof
    Note over B,S: before the credit runs out
    B->>M: POST /private/orders (step 2, naming the signed start value)
    B-->>P: event: offer of step 2
    P-->>App: events (long polling)
    App->>W: taler://pay/…
    W->>M: claim, pay
    M-->>B: paid
    B->>S: transactionLimit raised (TransactionEventResponse)
    Note over App,S: the driver stops, the vehicle is full, the limit is reached, or a step is not paid
    S-->>B: TransactionEvent Ended, signed end meter value (Transaction.End)
    B-->>P: event: meterValue (the signed end value)
    Note over B: settles only with both signed values (5.4)
    B->>M: POST /private/orders/{order_id}/refund
    B-->>P: event: settlement (signed statement naming both values)
    P-->>App: events (long polling)
    Note over App: checks both values and the settlement statement
    W->>M: refund picked up (auto_refund)
```

### 5.4 Settlement

When a session ends, the operator's backend calculates its price by the EV Taler tariff and the price statement the
steps name, from the meter values at its start and end. It refunds what was paid beyond it, from the last step back,
as a refund never exceeds what its order took. Then it signs a **settlement statement** with a `payments` key:

```json
{ "@context": "https://open.charging.cloud/contexts/wwcp/roamingNetwork/evTalerSettlement/v1",
  "roamingNetworkId": "QA", "EVSEId": "DE*GEF*E1*1", "sessionId": "kq3Vd0sY0f9hJ2bW8Qm1tA",
  "merchantPublicKey": "<as in evTaler>",
  "chargingTariffId": "DE*GEF*T_DC", "priceStatement": "<digest>",
  "start": "2026-10-28T09:12:04.000Z", "end": "2026-10-28T09:41:37.000Z",
  "meterValues": [ { "signedMeterData": "<Base64>", "encodingMethod": "OCMF", … }, { "<at the end>": "…" } ],
  "energy": "13.412", "currency": "EUR",
  "orders": [ { "orderId": "2026.301-01ABCDEF1", "amount": "3.25" }, … ],
  "price": "8.72", "paid": "9.75", "refunded": "1.03",
  "role": "chargingStationOperator", "signer": "DE*GEF", "signedAt": "2026-10-28T09:41:40.000Z",
  "algorithm": "ES256", "keyId": "<key @id>", "value": "<Base64>" }
```

Its signature input is its canonical JSON without `value`, `@context`, `algorithm` and `keyId` included, as of a
price statement (12.1); the key is a signing key of the operator that may sign `payments`, valid at `signedAt`. Its
`start`, `end` and `signedAt` are written as `yyyy-MM-ddTHH:mm:ss.fffZ`, and refused in any other form. The
meter values are as the meter signed them, e.g. OCMF, and checked with the measurement keys the station proof gives
for the meter or the station. Settlement statements are no content: no history and no checkpoint takes them. The app
gets one as the last event of its session and keeps it (decision D5).

**No settlement without both signed meter values.** The price of a session is calculated from what a calibrated
meter measured at its start and at its end, and the driver must be able to check it: in Germany, values used in
business must come from a meter used as intended, and a bill resting on them must be easy for its recipient to
check (§ 33 MessEG). So the two signed values are conditions of the settlement, not attachments to it:

- **Both are given to the driver, each as soon as there is one** (5.6): the start value as a `meterValue` event
  before step 2 is offered, the end value as a `meterValue` event before the settlement, and both again in the
  settlement statement.
- **The contract terms carry the start value.** Every order from step 2 on names it in `extra.wwcp` (5.2), so that
  the merchant's signature binds the operator to the start value of the session it is paid for. This is as far as
  GNU Taler goes: it holds no payment back until a condition is met. What it gives is the refund until the refund
  deadline, which therefore lies after the latest end of the session plus the time the end value and the settlement
  take (5.2).
- **A settlement statement names both**, and a reader refuses one without both, with a value the measurement keys of
  the station proof do not verify, with values of two meters, with a start value other than the one the contract
  terms name, or with an end value before or below the start value.
- **Without both, the session has no price by the tariff:** the operator refunds every step in full. It does so as
  well when the end value has not come shortly before the refund deadline, as no refund is possible after it.

### 5.5 What GNU Taler can not do: collect afterwards

Taler payments are pushed by the payer; nothing can be debited later. What may come after the last step, such as
parking time after charging or a minimum price, is therefore paid beforehand: a **reserve** in step 1, e.g. 30 minutes
of parking time, refunded at the settlement as far as it is not used. A tariff whose cost can not be bounded
beforehand, such as parking time without a limit, can not be paid in full with EV Taler: the operator ends the
session when the credit, the reserve included, is used, and what accrues beyond that is not collected this way
(open point 2).

### 5.6 At the charging station: OCPP 2.1

The operator's backend starts, limits and stops charging through its charging station management system, outside
WWCP_POI. OCPP 2.1 has what a session in steps needs:

- **The driver at the EVSE: a dynamic one-time password.** OCPP 2.1's `WebPaymentsCtrlr`, of a station or of one of
  its EVSEs, makes a URL from its `URLTemplate` that carries a time-based one-time password (TOTP): an HMAC, SHA-256 by
  default, of the current time slot (`ValidityTime`, 30 s by default) under a `SharedSecret` the station shares with
  its charging station management system, written in `Length` letters and digits, 12 by default. The station shows
  the URL as a dynamic QR code or gives it over BLE or NFC, to a phone or to a vehicle; for EV Taler it is the same
  URL. Only whoever reads it there can name the TOTP, and every EV Taler session must (decision D8, section 6). The
  backend checks it with the shared secret of that EVSE, or of its station where the station has one controller for
  all its EVSEs, against the current slot and the one before and after it, as the clocks of the station and the
  backend differ and a driver takes a moment: a TOTP is valid for about three slots. Against one photographed or
  passed on helps a short validity time, which the operator sets at its stations, e.g. 3 s where 30 s are too long,
  down to 1 s. A TOTP is not taken once only: in distributed systems a request lost to a network failure would then
  lose its TOTP as well. A station giving no such TOTP offers no EV Taler: a static QR code proves nothing about who
  reads it.
- **Where the URL leads: the web payment page** (decision D10). The URL of the dynamic code leads to a page of the
  charging station management system made for it, a page of its own as the display of a charging station is, and so
  best served by an HTTP server of its own (Hermod's `HTTPServer`), apart from the management system's other APIs.
  Called, it checks the TOTP of the URL. Where that fits, the page shows the EVSE, its tariffs and the ways to pay,
  EV Taler among them, and the management system tells the station that a web payment has begun at this EVSE, with
  its timeout (`NotifyWebPaymentStarted`). Once a tariff and, where offered, the options of charging (the most time,
  the most cost, …) are chosen and paid, the management system starts charging at the EVSE, as the next point says.
- **Start, limited to the credit.** A remote start at the EVSE, with an `idToken` of type `Central` that names the
  EV Taler session and no driver, and the limit of step 1:

  ```json
  [2, "a1", "RequestStartTransaction", {
    "evseId":           1,
    "remoteStartId":    4711,
    "idToken":          { "idToken": "kq3Vd0sY0f9hJ2bW8Qm1tA", "type": "Central" },
    "transactionLimit": { "maxEnergy": 5000 }
  }]
  ```

  A `transactionLimit` takes `maxEnergy` (Wh), `maxTime` (s), `maxCost` (in the currency of the tariff) and `maxSoC`
  (%). The backend uses the dimension its steps cover: `maxEnergy` for steps in kWh, `maxTime` for steps in minutes,
  and `maxCost` only where the station calculates the cost itself, by the same tariff. OCPP 2.1's own JSON schema has
  no `transactionLimit` in `RequestStartTransactionRequest`; WWCP_OCPP takes it there as an extension. A station
  keeping to the schema gets the limit of step 1 in the answer to the `TransactionEvent` that tells of the start.
- **The signed start value.** The station signs its readings (`SampledDataCtrlr.SignReadings`) and sends the energy
  register at the start and the end of a transaction (`TxStartedMeasurands` and `TxEndedMeasurands` with
  `Energy.Active.Import.Register`). Its `TransactionEvent` with `eventType` `Started` then carries the start value in
  the context `Transaction.Begin`, with its `signedMeterValue`: `signedMeterData` as the meter signed it, e.g. OCMF,
  `signingMethod`, `encodingMethod` and `publicKey`.
- **The credit raised.** Each step paid raises the limit in the answer to the station's next `TransactionEvent`:

  ```json
  [3, "b7", { "transactionLimit": { "maxEnergy": 10000 } }]
  ```

  The backend need not wait for the next periodic `Updated` event: a `TriggerMessage` for a `TransactionEvent` asks
  for one at once.
- **The end and the signed end value.** At the limit the station ends the transaction itself, with the
  `stoppedReason` `EnergyLimitReached`, `TimeLimitReached`, `CostLimitReached` or `SOCLimitReached`; when a step is
  not paid by its deadline, the backend ends it with `RequestStopTransaction`. The `TransactionEvent` with `eventType`
  `Ended` carries the end value in the context `Transaction.End`, signed as the start value. With both, the backend
  settles the session (5.4).


## 6. Asking for offers over POI_API

A POI server makes offers for the operators it has an **EV Taler backend** for: an interface the application hosting
it provides, as it provides `AuthorizeStatusUpdate`, which talks to the operator's instance and to its charging
station management system. That application is the operator's charging station management system (decision D7): it
serves the offers itself, at the `offersURL` of its `evTaler`, follows the history of its roaming network as every
POI server does, and holds the access token of its merchant instance and the key for payments its settlement
statements are signed with, which no other server should hold. A RoamingHub publishes the `offersURL` with the rest
of `evTaler` and makes no offers. Elsewhere the endpoints answer 404, and the app goes to the `offersURL` of the
operator.

```
POST ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/evTaler/sessions
     { "totp": "<the TOTP the EVSE gives right then>", "exchange": "<masterPublicKey>",
       "step": { "quantity": "5", "unit": "kWh" }, "cap": "30.00" }
     → 201 { "sessionId", "secret", "events": "<URL>", "offer": { … } }
     → 403 without the TOTP the EVSE gives right then, missing, wrong or past alike; never 401 (decision D9)
     → 409 when the EVSE takes no session now (no vehicle plugged in, one charging already)
     → 422 when the step or the exchange is not accepted, with the step sizes that are

GET  ~/RNs/{RN_Id}/evTaler/sessions/{sessionId}/events?after={seq}&timeout_ms={ms}
     Authorization: Bearer <secret>
     → { "events": [ { "seq": 4, "type": "offer", … }, … ] }   waits for the next one (long polling)

POST ~/RNs/{RN_Id}/evTaler/sessions/{sessionId}/stop
     Authorization: Bearer <secret>
```

| Event | Content |
|---|---|
| `offer` | `step`, `orderId`, `talerPayURI` (as the merchant backend gave it), `amount`, `covers`, `payDeadline`, and the order as the backend posted it |
| `paid` | `step`, `orderId`: the credit is raised |
| `refused` | `step`, `description`: an offer of the backend failed a check of the server and was not relayed; the session ends |
| `unpaid` | `step`: its deadline passed; charging ends when the credit is used |
| `meterValue` | a signed meter value as the meter gives it, at least the one at the start, before step 2 is offered, and the one at the end, before the settlement (5.4) |
| `stopped` | `reason`: `driver`, `vehicle`, `cap`, `unpaid` (a step was not paid, and the credit is used), `limit` (the credit is used), `operator`; and a `description` where there is one |
| `settlement` | `statement`, the settlement statement (5.4), and `refunds`, each `orderId`, `amount` and `talerRefundURI`; without both signed meter values no statement, and every step refunded in full |

- **Events stay** until the settlement and the `auto_refund` time after it, numbered per session, and are read again
  from any number: a phone loses its connection while its driver is having a coffee. Long polling, as Taler's own API
  uses it, comes first; a WebSocket topic can follow (decision D4). A session settled without any step paid has no
  refund to pick up: it is kept ten minutes, for its app to read how it ended. At most 100,000 sessions are held;
  beyond, the settled ones are forgotten, those settled first first, never an open one.
- **The secret** is 256 random bits, given once, kept by the server only as its hash (as API keys are). It names no
  driver; nothing else does either.
- **The driver at the EVSE** (decision D8): a session is made only with the TOTP the EVSE gives right
  then (5.6), read from its dynamic QR code or over BLE or NFC. The backend checks it with the shared secret of that
  EVSE before the EVSE is held, an order is made or the charging station management system is asked whether the
  EVSE takes a session: without a valid TOTP nothing is held, and the client learns nothing of the EVSE, not even
  whether a vehicle is plugged in. The check keeps no state: a TOTP is valid for its time slot and the one before and
  after it, however often it is named; against one photographed or passed on helps the short validity time the
  operator sets (5.6). A TOTP missing, wrong or past is answered alike, 403, and never 401 (decision D9): RFC 9110
  lets a server answer 401 only with a `WWW-Authenticate` header naming at least one challenge (15.5.2), an
  authentication scheme whose credentials the client sends in its `Authorization` header (11.6). The TOTP is no such
  credential: it is a part of the request, in its body, as the URL of the code gives it, and no scheme carries it. A
  401 without the header breaks the RFC, and one with a scheme made up for it names a scheme no client knows. 403 is
  a request the server understood and refuses, which the client may repeat with new credentials (15.5.4): with the
  code read again. The events and the stop of a session, whose secret is a credential of the scheme `Bearer`, answer
  401 with `WWW-Authenticate: Bearer`. An EVSE whose station gives no TOTP offers no EV Taler.
- **The server checks before it relays** what the backend gives it, against the version it holds: the merchant base
  URL of the `taler://pay` URI and the order's merchant are those of `evTaler`, its exchanges are among those of
  `evTaler` in the tariff's currency, `extra.wwcp` names this EVSE, this session, the step after the last one, the
  EV Taler tariff and the price statement the session began with, and from step 2 on the signed start value the
  station sent, and the amount is the quantity at that price (plus flat fee and reserve in step 1). An offer failing a
  check is not relayed, and the session ends.
- **Limits:** sessions only where the backend accepts one (409 otherwise), one at an EVSE at a time, and a few open
  per client, four by default. The client is counted as the server counts its heavy reads: by its address, an IPv6
  one by its /64, behind a trusted proxy the one the proxy names. The limits of the client are checked first, then the
  TOTP, then whether the EVSE has a session; then the station is proven, which takes one of the heavy reads the client
  may make, and last the backend is asked to start. A start the limits refuse costs the server no signature check.
- **A payment not known:** a step is unpaid when the merchant backend says so after its payment deadline. Where it
  does not say, failing or not reached, it is asked again, ten minutes after the deadline at most; then the step is
  taken as unpaid, and the operator is told. A step paid while the backend did not reach the merchant backend counts
  once it is reached again, and the session and its EVSE are never held without an end.
- **The backend's access** to the operator's instance is a token with only the permissions offers need
  (`orders-write`, reading orders, `orders-refund`, GNU Taler's scope `order-mgmt`), kept owner-only as the server
  keeps its keys.
- **The station is proven as an app proves it:** the server pins the trust anchor of its roaming network, makes the
  proof of the EVSE's station from the head it holds when a session is asked for, verifies it, and checks every offer
  against that station and the price statements current then, with phase 2's `EVTalerContractTerms.TryVerify`. From
  step 2 on that verifies the signed start value too, with a transparency software the server is given.
- **The answers:** 201, or 404 where the EVSE offers no EV Taler or no sessions are made here for its operator, 403
  without the TOTP the EVSE gives right then (D8), missing, wrong or past alike, never 401 (D9), 409 when the EVSE
  takes no session now or has one, only after a valid TOTP, 415 for a body that is no `application/json`, 422 for a
  step, an exchange or
  a cap not accepted, with `acceptedSteps` where the step is not, 429 for a client with too many sessions open or with
  all its heavy reads made, 502 when the offer of step 1 was refused, in the words of the server's check, or when the
  systems of the operator failed. What failed there, a merchant backend not reached or a charging station management
  system answering with an error, is told to the operator (`OnError`), not to the client; so is a failure to start
  charging once step 1 is paid, which the driver sees as `stopped` by the operator. Reading the events or stopping
  with another secret, or of an unknown session, is answered alike, 401 with `WWW-Authenticate: Bearer`, the scheme
  its secret is sent in (D9).


## 7. Evidence: what the app checks and keeps

**Before the driver pays:**

1. The proof of the charging station (8.4), against the identity keys of the roaming network operator the app pinned
   (8.6): the EVSE belongs to the operator, and the operator's `evTaler` is as the proof gives it.
2. The current price statement of the EVSE (12.4) and the EV Taler tariff (4.3).
3. The offer: its `taler://pay` URI names `merchantBaseURL` of `evTaler`; its amount is the step at the price of 2;
   `extra.wwcp` names the EVSE, the session, the step, the tariff and the statement. An app embedding the wallet's
   core sees the contract terms after claiming and also checks `merchant_pub` against `merchantPublicKey` and the
   exchanges against `evTaler`. An app handing the URI to a separate wallet checks at least the merchant base URL:
   the wallet then gets the contract from that merchant, signed by its instance.
4. From step 2 on, the signed start value: verified with a measurement key the station proof gives for the meter or
   the station, and the one `extra.wwcp` of the offer names (5.4).

**How exactly** (phase 2: `EVTalerContractTerms.TryVerify`, `EVTalerSettlement.TryVerify`):

- **The amount.** Where the session is priced by one element without restrictions, of `ENERGY`, `TIME` and `FLAT`
  components each at most once, and its tariff has no minimum or maximum price (`EVTalerRates`), a reader
  recalculates it: what the step covers at the gross price of its dimension, rounded up to the minor unit of the
  currency (open point 3); step 1 adds the flat fee, and the rest of its amount is the reserve the app shows. Where
  the session is priced by energy and time, the amount is at least that, an estimate settled at the end (5.1). Other
  prices are not recalculated, and the app says so.
- **The meter values.** WWCP_POI reads no OCMF and no other format of a meter: a transparency software verifies a
  value with a key and tells its meter, time and energy register (`EVTalerMeterValueVerifier`), as in example A10.
  WWCP_POI chooses the key from the station proof: of the energy meter of the EVSE or of the station, the one the
  value names by its `publicKey`, else the only one there is; no key is tried after another. The value must name the
  serial number of that meter or station.
- **The price of the session**, where the prices are of that kind: the flat fee, the energy from the start value to
  the end value and the time between them, each billed in its step size, rounded to the nearest minor unit, half away
  from zero. A settlement statement of another price is refused.
- **Numbers out of range.** All of it is calculated in `System.Decimal`, as the cost of a session (SPECIFICATION.md,
  14.8). A session with a price component beyond it is not recalculated, as one of other prices. Where the components are
  within it, but not what is calculated of them, e.g. the Wh of the kWh, the step or the settlement statement is refused.

**Afterwards, kept in one file**, as in example A10: the station proof, the price statement and later its proof in a
checkpoint (12.3), the contract terms of every step with the merchant's signature, the wallet's record of each
payment, the signed meter values, the settlement statement and the refunds. From it alone a dispute is decided:

| Question | Answered by |
|---|---|
| Was this the operator's price when the session began? | price statement, its checkpoint proof, the station proof |
| Did I pay the operator, and not someone else? | contract terms signed by `merchant_pub`, which the station proof gives |
| Did I get what I paid for? | the meter values at the start and the end, signed by a key the station proof gives; without both, nothing was owed (5.4) |
| Was the rest refunded? | the settlement statement signed by the operator, naming both meter values, and the refunds |


## 8. Security and privacy

- **Redirected payments** (fake QR codes, a rogue relay, a changed backend configuration): caught by the merchant
  check against the signed `evTaler` (sections 6 and 7). A stolen `payments` key could change `evTaler`; the change is
  in the history for everyone to see, and the key can be kept offline (4.4).
- **Taken orders:** an order is claimed with its claim token, which only the session gets, and is then bound to
  one wallet's nonce: another wallet is refused.
- **The wrong vehicle:** the app shows the EVSE as it is labelled; the backend starts a session only where a vehicle
  is plugged in and not charging, and step 1 must be paid within minutes. The TOTP is checked with the secret of the
  EVSE the request names, so a TOTP read at one EVSE starts no other (unless their station has one controller for
  all of them).
- **Spam:** see the limits of section 6; an order costs the merchant backend little, and an unpaid one expires at its
  payment deadline.
- **An EVSE held without paying** (security review 2026-11-11, E1): a session holds its EVSE from its start, before
  step 1 is paid, for the payment deadline of step 1. It is made only with the TOTP the EVSE gives right then
  (decision D8): whoever keeps a driver from the EVSE must stand at it, or be sent its TOTP by someone who does, for
  every session anew and within the validity time the operator sets (5.6). A web page asking from the browsers of
  its visitors has no TOTP to give, and a static QR code proves nothing; so neither "who pays first charges" nor a
  static code takes its place.
- **Refunds** follow the settlement only and never exceed what was paid.
- **Privacy:** contracts, events and statements name the EVSE and the session, never the driver; vehicle identifiers
  (e.g. those of ISO 15118) go into none of them. The operator learns amounts, times and the EVSE, as with cash.
  The offers server sees the client's address and keeps it no longer than its limits need: while the session is open.
  A settled session keeps neither it nor the station proof and the price statements, only its events. A TOTP names
  no driver, and none is kept.


## 9. Implementation in WWCP_POI

**Phase 1, content** (WWCP_POI2 and WWCP_POI3), done 2026-10-29:

- `PaymentOptions.EVTaler`, and `paymentOptions` an open set of names (D1).
- `EVTalerMerchant` and `EVTalerExchange`, the operator's property `evTaler`, without `offersURL` for now: JSON and
  CBOR, strict parsing (HTTPS base URLs ending in `/`, keys in GNU Taler's canonical form, ISO 4217 codes, exchanges
  ordered and each once, each with a name), change sets, the check that a pool or pool template naming `EVTaler` has an
  operator with `evTaler`, after the last change of a change set; `TryGetEVTalerTariff`, `EVTalerExchangesAt` and
  `PaymentOptionName` for "EV Taler (provider)".
- The usage `payments` (D3); `EV_TALER` predefined in `paymentMeans`.
- docs (`ChargingStationOperator.md`, `ChargingPool.md`, `ChargingPoolTemplate.md`, `ChargingTariff.md`), the usage in
  SPECIFICATION.md 4.1 (8.2 stays as it is: `evTaler` is no child array), `EVTalerTests`; example A15: `DE*GEF` accepts
  EV Taler and a station proof gives it.
- OCPI and DATEX II publishers leave it out: they publish only the payment options they know, unchanged.
- POI_API tells how charging at an EVSE or a pool is paid, `GET …/EVSEs/{EVSE_Id}/evTaler` and `…/CPs/{CP_Id}/evTaler`
  (404 where there is none), so that no client repeats the rules of 4.3. The hub's web interface shows the merchant on
  the operator's page and "EV Taler (…)" with the tariff of each EVSE on the pages of pools and EVSEs.
- Not in the hub's web interface: changing `evTaler`. The hub signs only what its roaming network operator owns, and a
  change set waits for signatures (SPECIFICATION.md, 4.2) only once an owner signed it; the operator changes its merchant
  with its own key for `payments`, from its own software.

**Phase 2, steps and evidence**, needing no Taler service (WWCP_POI3, `EVTaler/`), done 2026-11-05:

- `EVTalerStep` and `EVTalerCovers`, the object of `extra.wwcp`, with the signed start value from step 2 on as OCPP
  2.1 sends it (`EVTalerSignedMeterValue`); `EVTalerContractTerms`, contract terms of version 0, and
  `EVTalerPayURI`; the checks of section 7 against a verified charging station and the price statements the app
  holds, one step after the other (`TryVerify`).
- `EVTalerSettlement`: signed with a key for `payments` and checked as price statements are, refused without both
  signed meter values (5.4), its price recalculated where the prices allow it (7).
- `EVTalerRates` and `EVTalerAmounts`: GNU Taler's amounts, the rates of a session, the rounding of open point 3.
- `EVTalerEvidenceTests`, and [example A16](../examples/exampleA16.md): a session paid in two steps, settled, and
  its evidence in one file, from contract terms as a merchant backend makes them.

The merchant's signature over contract terms is checked by the wallet, with Taler's own hashing of contract terms;
WWCP_POI checks only that the merchant is the operator's. Doing it as well would mean implementing that hashing.

**Phase 3, offers**, in an assembly of its own, `WWCP_POI3_EVTaler`, so that WWCP_POI3 does not depend on Taler, done
2026-11-10:

- `EVTalerOffersAPI`: the endpoints and events of section 6 on a `POI_API`, the sessions with their secrets kept as
  hashes, long polling, the limits, and the checks of every offer before it is relayed (`EVTalerOfferSession`);
  `IEVTalerBackend`, the interface of an EV Taler backend.
- `TalerMerchantClient`: a small client of the merchant API, making orders, waiting for their payment by long polling
  and granting refunds. No webhooks: the backend asks for the payment of each step it offered until its deadline.
- `EVTalerStepBackend`: the backend of an operator, at its charging station management system (D7). It makes the steps
  as orders, starts charging when step 1 is paid, limited to the credit, raises the limit with every step paid, offers
  the next step once the share `NextStepAt` of the last one is delivered and the station gave its signed start value,
  and settles: the price by the tariff from both signed meter values, refunds from the last step back, the settlement
  statement signed with its key for payments; without both values every step refunded in full. It takes sessions
  priced by the simple profile of `EVTalerRates` only. Charging is behind `IEVTalerChargingControl`, which the charging
  station management system implements with OCPP 2.1 (5.6).
- `offersURL` in `evTaler`, optional; `EVTalerContractTerms.TryGetSessionPrices`, the prices of a session as the backend
  makes its steps and an app checks them.
- `EVTalerOffersTests`: sessions over HTTP against a merchant backend and a charging station management system the test
  plays, paid in steps, charged and settled, the app checking every step and the statement as phase 2 does; refusals;
  offers failing a check; an unpaid step; the cap; a session without the end value.
- After the security review of 2026-11-11 (E2 to E5): the limits count a client as the heavy reads of `POI_API` do
  (`ClientKeyOf`), before the station is proven, which takes a heavy read (`TooManyHeavyReads`); sessions without a
  step paid are kept ten minutes, at most `MaxSessions` held, and a settled one keeps neither its client nor the proof;
  what failed at the operator goes to `OnError`, the client is told only that it failed; the watch of a payment always
  ends its step, unpaid only once the merchant backend says so or `UnknownPaymentWait` passed. E1, an EVSE held
  without paying, is decided by D8.
- Decision D8, done 2026-11-12: the request names `totp`; after the limits of the client the backend checks it,
  `IEVTalerBackend.IsCurrentTOTP`, with the web payments of the EVSE its charging station management system knows
  (`IEVTalerChargingControl.WebPaymentsOf`, `EVTalerWebPayments`: the shared secret, the validity time, the length and
  the hash algorithm of the `WebPaymentsCtrlr`), with Hermod's `TOTPGenerator`, keeping no state; only then is it asked
  whether the EVSE has a session, and the station proven. 403 alike without a current TOTP; an EVSE whose web payments
  are not known is reported with `OnError`, one whose settings can not be used as well, answered 502. The
  authentication mode `SecureDynamicQRCode` with its `channels`, needed by a pool naming `EVTaler` (4.1), and example
  A15 naming both.
- Decision D9, done 2026-11-12: a session asked for without a current TOTP is answered 403, missing, wrong or past
  alike, never 401 (6); reading the events or stopping without the secret of the session is answered 401 with
  `WWW-Authenticate: Bearer`. `A_session_without_the_one_time_password_is_forbidden_not_unauthorized` holds both.
- Decision D10, of 2026-11-13, not built: the URL of the dynamic code leads to a web payment page of the charging
  station management system, on an HTTP server of its own (5.6). It is no part of WWCP_POI.
- For such a page calling its backend in its own process, without an offers server and without a history of the
  roaming network (2026-12-15): `ChargingStationProofClient` asks a POI server for an EVSE as an app does, at the URLs
  of a trust anchor pinned beforehand, the next where one does not answer, and gives it as `ProvenEVSE`: its charging
  station, verified against the trust anchor or the one the key statements of the operator lead to from it, and its
  current price statements, what `EVTalerSessionContext` needs. `EVTalerOfferChecker` holds the checks of every offer
  the offers server makes (`EVTalerOfferSession` uses it), for whoever relays the offers of a backend: the backend
  checks none of its own. The page still checks the TOTP, holds one session per EVSE and limits its clients, as
  `EVTalerOffersAPI` does before `StartSession`.
- A price statement without `validUntil` is valid until the next one, so a server that did not get the next one, or
  keeps it back, gives the old one validly signed (2026-12-22). A page keeping `LastSeenVersions` and giving it with
  every `GetEVSE` passes over a server giving an earlier price statement than it saw, another one in its place or none,
  or an older version of the roaming network, and takes the next URL; `OutdatedAnswers` names such servers, also where
  the next one proves the EVSE. Several servers need not agree: with a single one that answers, drivers can still pay.
  It is local state (SPECIFICATION.md, 13.5), kept across a restart with `ToJSON` and `TryParse`, and forgotten with
  `Forget`. All URLs together are asked for `TotalTimeout`, 30 seconds by default, each for an equal share of what is
  left.
- Not yet: `IEVTalerChargingControl` at the charging station management system of CSMSCLI, with OCPP 2.1's
  RequestStartTransaction and its transactionLimit, the limit raised in the answer to the next TransactionEvent, the
  signed meter values of Transaction.Begin and Transaction.End, the web payments of its stations, as their
  `WebPaymentsCtrlr` is set, and the web payment page of D10 with its NotifyWebPaymentStarted (5.6).

**Phase 4, later:** wallets paying the steps of an accepted session alone; Taler's token families (contract terms of
version 1, e.g. discount tokens) for charging tariff offers (9.4), so that `maxSessionsPerContract` applies without
knowing the driver; e-mobility providers as merchants of their own offers; wallets in vehicles.


## 10. Decisions needed

| | Question | Options | Recommended |
|---|---|---|---|
| D1, decided 2026-10-29: (a) and an open set | How does "EV Taler (provider)" appear in the data? | (a) `EVTaler` in `paymentOptions`, the exchanges with names in the operator's `evTaler`; (b) a name per exchange in `paymentOptions`, e.g. `EVTaler (Example Exchange)` | (a), and `paymentOptions` an open set like `facilities`, so that the next option does not lock out older servers |
| D2, decided 2026-10-29: (a) | Where does the merchant live? | (a) the operator; (b) each pool; (c) each tariff | (a): one merchant per operator, in every station proof |
| D3, decided 2026-10-29: (a) | Which key signs `evTaler`? | (a) a new usage `payments`; (b) `party`, as the operator's other properties | (a): it redirects money |
| D4, decided 2026-11-05: (a), (b) later | How do offers reach the app? | (a) HTTP with long polling; (b) a topic of the history's WebSocket | (a) first: it survives a phone losing its connection; (b) later |
| D5, decided 2026-11-05: (a) | Does the operator sign settlement statements? | (a) yes, not in checkpoints; (b) yes, and checkpoints name them, as price statements; (c) no | (a): evidence for the driver, no load on histories |
| D6, decided 2026-10-29 and 2026-11-05: "EV Taler", without "GNU" | The name | "GNU EV Taler"; "EV Taler" | "EV Taler" in the data (`EVTaler`, `evTaler`, `EV_TALER`) and as the name of what is built here; "GNU" is left out, as it names GNU packages. GNU Taler stays the name of the payment system it uses. |
| D7, decided 2026-11-10: (a) | Where does the EV Taler backend of an operator run? | (a) at its charging station management system, which serves the offers itself; (b) in the RoamingHub, for the operators it hosts; (c) the hub serving the offers, the charging station management system the backend, joined by an SSH subsystem of WWCP_Node | (a): the access token of the merchant instance and the key for payments stay with the operator, and OCPP 2.1 is there |
| D8, decided 2026-11-12: (a) | How is an EVSE kept from being held by sessions no driver at it asked for (E1)? | (a) every session names the dynamic TOTP of OCPP 2.1 the EVSE gives right then, as a QR code, over BLE or NFC; (b) "who pays first charges": offers of step 1 to several sessions at an EVSE, the EVSE held only by the one paid first; (c) a static code shown at the station | (a): it proves that the driver is at the EVSE, which is what OCPP 2.1's dynamic QR codes are for; without it the offers are an open side door, so an EVSE whose station gives no TOTP offers no EV Taler. Neither (b) nor (c) takes its place |
| D9, decided 2026-11-12: (a) | Which status answers a session asked for without a current TOTP? | (a) 403 alike, the TOTP missing, wrong or past; (b) 401 where it is missing, 403 where it is wrong or past | (a): RFC 9110 lets a server answer 401 only with a `WWW-Authenticate` header naming a challenge (15.5.2), an authentication scheme whose credentials the client sends in its `Authorization` header (11.6). The TOTP is in the body of the request, and no scheme carries it: a 401 would break the RFC, or name a scheme made up for it that no client knows. 403 is a request understood and refused, which may be repeated with new credentials (15.5.4), the code read again; and alike it tells no one which of the three it was. 401 stays where a credential is sent in `Authorization`: the secret of a session, with `WWW-Authenticate: Bearer` |
| D10, decided 2026-11-13: (a) | Where does the URL of the dynamic code lead? | (a) A web payment page of the charging station management system; (b) the `offersURL` of the POI server; (c) a link into an app | (a): the management system shares the secret of the station, so it checks the TOTP where the URL is called, shows the EVSE, its tariffs and the ways to pay, EV Taler among them, tells the station of the web payment begun, with its timeout (`NotifyWebPaymentStarted`), and starts charging once a tariff and the options of charging are chosen and paid. A page of its own, as the display of a charging station is, on an HTTP server of its own (5.6) |


## 11. Open points

1. **Paying steps without asking:** a wallet that pays the further steps of a session its driver accepted, up to the
   cap, without asking again. To be discussed with the Taler developers; until then steps are as large as drivers
   want to confirm.
2. **Fees after the credit:** parking and idle fees beyond the reserve (5.5).
3. **Rounding:** step amounts to the currency's minor unit and up, the session's price to the nearest minor unit,
   half away from zero, as phase 2 checks them; a tariff rounding otherwise would need rules of its own. Taler
   amounts have more fractional digits than tariffs, coins have smallest denominations.
4. **Deposit fees** for small steps, and how much of them an operator bears (`max_fee`).
5. **Long sessions:** an AC session overnight keeps its first orders' refund deadlines and the wire transfers of the
   operator waiting; refund deadlines per step or an upper bound of the session's length.
6. **Currencies without an ISO 4217 code**, such as regional currencies on GNU Taler: tariffs take only ISO 4217 codes.
7. **A list of exchanges kept by the roaming network operator**, with names and master public keys, which operators
   would name instead of repeating them.
8. **Outages:** an exchange or merchant backend not reachable lets no step be paid; the session ends with its credit.
   A station or meter that gives no signed value at the start or the end leaves the session without a price: every
   step is refunded (5.4).
9. **AFIR:** whether EV Taler counts as a means of ad hoc payment the regulation requires (section 2).
10. **Restarts:** the offers server and the backend keep their sessions in memory. A restart ends them: a driver no
    longer reads the events, and orders paid and not yet settled are settled by hand, before their refund deadline.
    Keeping sessions in a store of their own, and the backend asking the merchant instance for its orders again, would
    let them go on.
11. **The URL of the dynamic code** (after D8, which settled E1 of the security review of 2026-11-11): where it leads
    is decided, to the web payment page of the charging station management system (D10, 5.6), and how the data say
    that an EVSE gives the dynamic TOTP as well: the authentication mode `SecureDynamicQRCode` of its pool (4.1).
    Still open: the names of the parameters by which an app, not a browser, finds the EVSE and the TOTP in the URL;
    how the page asks for an EV Taler session (section 6) when the TOTP of its URL has passed while the driver was
    choosing, e.g. the session asked for at once when the page is called; and what the page shows for a TOTP that
    does not fit, without telling anything of the EVSE.


## References

- GNU Taler, merchant backend API: https://docs.taler.net/core/api-merchant.html
- The `taler` URI scheme, Internet-Draft: https://datatracker.ietf.org/doc/html/draft-grothoff-taler-00
- Taler Operations AG, merchant backend service at `my.taler-ops.ch`, terms of service:
  https://git.gnunet.org/taler/merchant/file/contrib/merchant-tos-tops-v0.en.rst.html
- GNU Taler forms a new company to bring its payments to Germany (2026-10-22): https://zeli.app/story/50197404
- WWCP_POI: [SPECIFICATION.md](../SPECIFICATION.md), sections 4.1 (keys and usages), 8.4 (proofs), 9.2 (effective
  members), 9.4 (charging tariff offers), 12 (prices at runtime); [ChargingPool](../docs/ChargingPool.md),
  [ChargingTariff](../docs/ChargingTariff.md), [ChargingStationOperator](../docs/ChargingStationOperator.md);
  [example A10](../examples/exampleA10.md)
