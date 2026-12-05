namespace MilsimPlanning.Import.Mapping;

/// <summary>
/// Header names seen in real ticketing exports, mapped to roster fields.
///
/// Two rules carry most of the weight:
///  * BUYER columns are kept apart from ATTENDEE columns. One order with three attendee tickets becomes three
///    players (board C03), and the buyer's email is used only when an attendee has none.
///  * PAYMENT columns are matched on purpose so they can be refused on purpose. Price, card, total, fees and
///    address are dropped before storage and never written (BUILD-PLAN acceptance test).
/// </summary>
internal static class HeaderVocabulary
{
    /// <summary>Exact header names. Matching one of these is a High-confidence match.</summary>
    internal static readonly Dictionary<string, RosterField> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        // --- attendee name -------------------------------------------------
        ["name"] = RosterField.Name,
        ["full name"] = RosterField.Name,
        ["fullname"] = RosterField.Name,
        ["full_name"] = RosterField.Name,
        ["attendee"] = RosterField.Name,
        ["attendee name"] = RosterField.Name,
        ["attendee full name"] = RosterField.Name,
        ["player"] = RosterField.Name,
        ["player name"] = RosterField.Name,
        ["participant"] = RosterField.Name,
        ["participant name"] = RosterField.Name,
        ["real name"] = RosterField.Name,
        // Eventbrite and most shops split the name. Several Name columns are joined, in file order,
        // so "First Name" + "Last Name" rebuilds one name without the leader mapping anything.
        ["first name"] = RosterField.Name,
        ["firstname"] = RosterField.Name,
        ["first_name"] = RosterField.Name,
        ["given name"] = RosterField.Name,
        ["last name"] = RosterField.Name,
        ["lastname"] = RosterField.Name,
        ["last_name"] = RosterField.Name,
        ["surname"] = RosterField.Name,
        ["family name"] = RosterField.Name,

        // --- attendee email ------------------------------------------------
        ["email"] = RosterField.Email,
        ["e-mail"] = RosterField.Email,
        ["email address"] = RosterField.Email,     // Google Forms writes exactly this.
        ["attendee email"] = RosterField.Email,
        ["player email"] = RosterField.Email,
        ["contact email"] = RosterField.Email,
        ["email_address"] = RosterField.Email,

        // --- buyer (the payer, not a player) --------------------------------
        ["buyer"] = RosterField.BuyerName,
        ["buyer name"] = RosterField.BuyerName,
        ["purchaser"] = RosterField.BuyerName,
        ["purchaser name"] = RosterField.BuyerName,
        ["order name"] = RosterField.BuyerName,
        ["billing name"] = RosterField.BuyerName,
        ["customer name"] = RosterField.BuyerName,
        ["buyer email"] = RosterField.BuyerEmail,
        ["purchaser email"] = RosterField.BuyerEmail,
        ["order email"] = RosterField.BuyerEmail,
        ["billing email"] = RosterField.BuyerEmail,
        ["customer email"] = RosterField.BuyerEmail,
        ["contact e-mail"] = RosterField.BuyerEmail,

        // --- callsign --------------------------------------------------------
        ["callsign"] = RosterField.Callsign,
        ["call sign"] = RosterField.Callsign,
        ["call-sign"] = RosterField.Callsign,
        ["handle"] = RosterField.Callsign,
        ["nickname"] = RosterField.Callsign,
        ["nick"] = RosterField.Callsign,
        ["what's your callsign?"] = RosterField.Callsign,   // Google Forms question text.
        ["whats your callsign?"] = RosterField.Callsign,
        ["your callsign"] = RosterField.Callsign,

        // --- team / side -----------------------------------------------------
        ["team"] = RosterField.Team,
        // A header that names a side maps to Side, not Team (ADVERSARIAL REVIEW M8). "team/side" stays
        // Team because that is the C03 column which doubles as the side filter.
        ["side"] = RosterField.Side,
        ["faction"] = RosterField.Side,
        ["force"] = RosterField.Team,
        ["unit"] = RosterField.Team,
        ["squad"] = RosterField.Team,
        ["platoon"] = RosterField.Team,
        ["which side"] = RosterField.Side,
        ["which side?"] = RosterField.Side,
        ["team/side"] = RosterField.Team,

        // --- discord ---------------------------------------------------------
        ["discord"] = RosterField.DiscordName,
        ["discord name"] = RosterField.DiscordName,
        ["discord_name"] = RosterField.DiscordName,
        ["discord handle"] = RosterField.DiscordName,
        ["discord username"] = RosterField.DiscordName,
        ["discord tag"] = RosterField.DiscordName,

        // --- ticket -----------------------------------------------------------
        ["ticket #"] = RosterField.TicketNumber,
        ["ticket no"] = RosterField.TicketNumber,
        ["ticket_no"] = RosterField.TicketNumber,
        ["ticket number"] = RosterField.TicketNumber,
        ["ticket id"] = RosterField.TicketNumber,
        ["barcode"] = RosterField.TicketNumber,
        ["order #"] = RosterField.TicketNumber,
        ["order id"] = RosterField.TicketNumber,
        ["order number"] = RosterField.TicketNumber,
        ["ticket type"] = RosterField.TicketType,
        ["ticket_type"] = RosterField.TicketType,
        ["ticket name"] = RosterField.TicketType,
        ["ticket class"] = RosterField.TicketType,
        ["item"] = RosterField.TicketType,
        ["product"] = RosterField.TicketType,
        ["lineitem name"] = RosterField.TicketType,
        ["registration type"] = RosterField.TicketType,

        // --- phone -------------------------------------------------------------
        ["phone"] = RosterField.Phone,
        ["phone number"] = RosterField.Phone,
        ["mobile"] = RosterField.Phone,
        ["cell"] = RosterField.Phone,
        ["telephone"] = RosterField.Phone,
    };

    /// <summary>
    /// Header fragments that mean money, cards, addresses or other things a roster must never hold.
    /// A column matching one of these maps to DoNotImport with High confidence: the engine is SURE it is unwanted.
    /// </summary>
    internal static readonly string[] NeverImportFragments =
    [
        // money
        "price", "amount", "total", "subtotal", "cost", "paid", "payment", "fee", "fees", "tax", "vat",
        "gross", "net ", "discount", "coupon", "refund", "currency", "payout", "revenue", "charge",
        // card and payment instruments
        "card", "cc ", "last4", "last 4", "cvv", "paypal", "stripe", "transaction", "receipt", "invoice",
        // address and other PII a roster does not need
        "address", "street", "city", "state/province", "postal", "post code", "postcode", "zip", "country",
        "billing", "shipping",
        // shop noise
        "sku", "variant", "quantity", "qty", "shop", "fulfillment", "vendor",
        // Someone else's details, which a roster must never carry. ADVERSARIAL-REVIEW-2 lists emergency
        // contacts as "never sent", and an Eventbrite export has an "Emergency Contact Name" column that
        // the fuzzy "name" rule happily joined onto the player's own name: "Maria Brennan Acme"
        // (ADVERSARIAL REVIEW M7).
        "emergency", "contact name", "contact email", "contact phone", "next of kin", "kin ",
        "company", "organisation", "organization", "employer", "job title", "dietary", "medical",
        "allerg", "insurance", "date of birth", "birth", "age",
    ];

    /// <summary>
    /// Fragments that suggest a field without naming it exactly. Checked after <see cref="Exact"/>,
    /// and reported as Medium confidence so the leader sees the guess is a guess.
    /// Order matters: the more specific fragment wins.
    /// </summary>
    internal static readonly (string Fragment, RosterField Field)[] Fuzzy =
    [
        ("buyer email", RosterField.BuyerEmail),
        ("purchaser email", RosterField.BuyerEmail),
        ("billing email", RosterField.BuyerEmail),
        ("buyer", RosterField.BuyerName),
        ("purchaser", RosterField.BuyerName),
        // These three come BEFORE "ticket", or "Ticket Holder Name" matches "ticket" first and the real
        // attendee's name is filed as a ticket number (ADVERSARIAL REVIEW M7).
        ("ticket holder name", RosterField.Name),
        ("ticket holder", RosterField.Name),
        ("holder name", RosterField.Name),
        ("attendee name", RosterField.Name),
        ("attendee email", RosterField.Email),
        ("email", RosterField.Email),
        ("e-mail", RosterField.Email),
        ("callsign", RosterField.Callsign),
        ("call sign", RosterField.Callsign),
        ("discord", RosterField.DiscordName),
        ("ticket type", RosterField.TicketType),
        ("ticket", RosterField.TicketNumber),
        ("order", RosterField.TicketNumber),
        // Side and Team are different things and must not share a field. C03 maps the Team column to the
        // SIDE filter; R03 maps "team" to the club ("Bravo-6 Airsoft"). With one field, every imported
        // player ended up labelled "BLUFOR" in Tracking, and a file carrying both columns lost the club
        // entirely because Team was already taken (ADVERSARIAL REVIEW M8).
        ("side", RosterField.Side),
        ("faction", RosterField.Side),
        ("allegiance", RosterField.Side),
        ("team", RosterField.Team),
        ("club", RosterField.Team),
        ("unit", RosterField.Team),
        ("phone", RosterField.Phone),
        ("mobile", RosterField.Phone),
        ("attendee", RosterField.Name),
        ("name", RosterField.Name),
    ];

    /// <summary>True when this header must never reach the roster, whatever else it looks like.</summary>
    internal static bool IsNeverImport(string header)
    {
        var h = " " + header.Trim().ToLowerInvariant() + " ";

        // "Email Address" and "E-mail address" are contact fields, not postal ones. Without this, the
        // "address" fragment below swallows the header Google Forms writes on every single export.
        if ((h.Contains("email", StringComparison.Ordinal) || h.Contains("e-mail", StringComparison.Ordinal))
            && !MoneyFragments.Any(f => h.Contains(f, StringComparison.Ordinal)))
        {
            return false;
        }

        return NeverImportFragments.Any(f => h.Contains(f, StringComparison.Ordinal));
    }

    /// <summary>The fragments that mean money, which override even a contact-looking header.</summary>
    private static readonly string[] MoneyFragments =
    [
        "price", "amount", "total", "cost", "paid", "payment", "fee", "tax", "card", "refund", "invoice",
    ];
}
