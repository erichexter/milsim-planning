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

        /* --- the name they go by on social ------------------------------------
         *
         * Board R03 draws a "facebook_name" column matched to a field and kept. There is one field
         * for the name somebody uses outside their own, so a Facebook name lands in the same place
         * as a Discord one. The screen calls it "Name on Facebook or Discord" for that reason: a
         * leader who pasted a Going list matches rows by that name, and a column the matcher does
         * not know is a column the leader has to set by hand on every import. */
        ["facebook"] = RosterField.DiscordName,
        ["facebook name"] = RosterField.DiscordName,
        ["facebook_name"] = RosterField.DiscordName,
        ["fb name"] = RosterField.DiscordName,
        ["name on facebook"] = RosterField.DiscordName,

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
    ];

    /// <summary>
    /// Phrases that mean the column is about SOMEBODY ELSE, or is sensitive personal data a roster has no
    /// business carrying. These are checked FIRST and are not subject to the e-mail carve-out below:
    /// "Emergency Contact Email" is an email, and that is exactly why it was being imported as the
    /// player's own address -- the emergency contact's address ended up on the player (re-verification 1).
    ///
    /// Matched by WHOLE WORD, never by substring. As substrings, "age" is inside "Ticket Package" and
    /// "Team Manager", and "kin" is inside "Parking", so those columns were being locked
    /// (re-verification 2).
    /// </summary>
    internal static readonly string[] SomebodyElseFragments =
    [
        "emergency", "contact name", "contact email", "contact phone", "next of kin", "kin",
        "company", "organisation", "organization", "employer", "job title", "dietary", "medical",
        "allergy", "allergies", "insurance", "date of birth", "birth", "birthdate", "birthday", "dob", "age", "guardian",
        "parent", "carer", "spouse", "partner name",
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
        ("facebook", RosterField.DiscordName),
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
        var tokens = Tokenize(header);
        if (tokens.Count == 0) return false;

        // 1. Somebody else's details first, BEFORE the e-mail carve-out. An emergency contact's address is
        //    an email address, and letting the carve-out see it first put that address on the player.
        if (SomebodyElseFragments.Any(f => ContainsPhrase(tokens, f))) return true;

        // 2. "Email Address" and "E-mail address" are contact fields, not postal ones. Without this, the
        //    "address" fragment swallows the header Google Forms writes on every single export.
        var mentionsEmail = ContainsPhrase(tokens, "email") || ContainsPhrase(tokens, "e-mail")
                            || ContainsPhrase(tokens, "e mail");
        if (mentionsEmail && !MoneyFragments.Any(f => ContainsPhrase(tokens, f))) return false;

        // 3. Everything else: money, cards, postal addresses, shop noise.
        return NeverImportFragments.Any(f => ContainsPhrase(tokens, f));
    }

    /// <summary>Splits a header into lower-case word tokens, dropping punctuation.</summary>
    private static List<string> Tokenize(string header)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();

        foreach (var c in header.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) current.Append(c);
            else
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
            }
        }

        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>
    /// True when the header's tokens contain the phrase's tokens as a run. Whole words only, so "age"
    /// matches "Age" and "Player Age" but never "Ticket Package".
    /// </summary>
    private static bool ContainsPhrase(List<string> tokens, string phrase)
    {
        var wanted = Tokenize(phrase);
        if (wanted.Count == 0 || wanted.Count > tokens.Count) return false;

        for (var i = 0; i + wanted.Count <= tokens.Count; i++)
        {
            var hit = true;
            for (var j = 0; j < wanted.Count; j++)
            {
                if (!string.Equals(tokens[i + j], wanted[j], StringComparison.Ordinal)) { hit = false; break; }
            }
            if (hit) return true;
        }

        return false;
    }

    /// <summary>The fragments that mean money, which override even a contact-looking header.</summary>
    private static readonly string[] MoneyFragments =
    [
        "price", "amount", "total", "cost", "paid", "payment", "fee", "tax", "card", "refund", "invoice",
    ];
}
