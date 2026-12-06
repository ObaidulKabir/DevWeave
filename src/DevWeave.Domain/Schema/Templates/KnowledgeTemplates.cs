using System.Text.Json.Nodes;
using static DevWeave.Domain.Schema.Templates.TemplateCategories;
using static DevWeave.Domain.Schema.Templates.TemplateParts;

namespace DevWeave.Domain.Schema.Templates;

/// <summary>
/// The platform's templates: one per canonical Knowledge type. Typical relations name only relation types that exist
/// today, with endpoints those types accept.
/// </summary>
public static class KnowledgeTemplates
{
    /// <summary>The version that gave the types that existed before templates theirs.</summary>
    public const string Version = "1.1";

    /// <summary>
    /// Types that had a 1.0 schema before templates existed. Each keeps every field of that schema, with the same rules,
    /// and adds help, examples, optional fields and the shared facets.
    /// </summary>
    public static IReadOnlyList<KnowledgeTemplate> Enriched { get; } =
    [
        new("strategy.goal", Version, "Goal", Strategy, "GOAL",
            "An outcome the product must achieve, stated so you can tell whether it was achieved.",
            "A feature or a task. Say what changes for users or the business; requirements say what to build.",
            [
                F("statement", "Outcome", "The outcome, in one sentence a stakeholder would agree with.", TemplateInput.LongText,
                    "Customers can order custom cakes online without calling the shop.", required: true),
                F("rationale", "Why it matters", "Why this outcome matters now.", TemplateInput.LongText,
                    "Phone orders take about 20 minutes of staff time each, during baking hours."),
                F("successMeasures", "Success measures", "How you will know it is achieved: a measure, a target and a date, one per line.",
                    TemplateInput.List, A("30% of custom-cake orders placed online by June 2027")),
                F("owner", "Owner", "Who is accountable for the outcome.", TemplateInput.Text, "Shop owner"),
                F("targetDate", "Target date", "When the outcome should be reached (YYYY-MM-DD).", TemplateInput.Date, "2027-06-30"),
            ],
            ["States an outcome, not a feature.", "Has at least one success measure with a number and a date.", "Someone owns it."],
            [
                new("contributes_to", "outgoing", "product vision", "The vision it is part of."),
                new("contributes_to", "incoming", "functional requirement, quality requirement, constraint, screen, flow", "What moves it forward."),
                new("serves", "outgoing", "persona", "Who benefits."),
                new("validates", "incoming", "feedback, lesson", "What people said or experienced that confirms or contradicts it."),
            ],
            ["Outcome stated.", "At least one success measure.", "An owner."],
            ["Goals are not built directly. A goal is covered when the requirements that contribute to it are ready to build."],
            """
            {"statement":"Customers can order custom cakes online without calling the shop.","rationale":"Phone orders take about 20 minutes of staff time each, during baking hours.","successMeasures":["30% of custom-cake orders placed online by June 2027"],"owner":"Shop owner","targetDate":"2027-06-30","facets":{"priority":"must","value":"high","confidence":"medium"}}
            """),

        new("strategy.assumption", Version, "Assumption", Strategy, "ASM",
            "Something the design relies on that is believed true but not yet proven.",
            "A fact you already have evidence for (record it where it is used) or a choice you made (use a decision).",
            [
                F("statement", "Assumption", "What is believed to be true, as a statement that could turn out false.", TemplateInput.LongText,
                    "Most WhatsApp customers are willing to pay by card online.", required: true),
                F("source", "Source", "Where the belief comes from.", TemplateInput.Text, "Conversations with regular customers"),
                F("confidence", "Confidence", "How sure you are, in words: low, medium or high.", TemplateInput.Text, "medium"),
                F("howToValidate", "How to find out", "The cheapest way to find out whether it is true.", TemplateInput.LongText,
                    "Ask 20 WhatsApp customers whether they would pay online when ordering."),
                F("validationOwner", "Who finds out", "Who will check it.", TemplateInput.Text, "Shop owner"),
                F("dueDate", "Find out by", "When it must be known (YYYY-MM-DD).", TemplateInput.Date, "2027-01-31"),
                F("status", "Status", "Where checking it stands.", TemplateInput.Choice, "unvalidated",
                    choices: ["unvalidated", "confirmed", "refuted"]),
            ],
            ["Could turn out false.", "Says how to find out.", "Has someone and a date to find out by."],
            [
                new("based_on", "incoming", "any item", "What needs another look if it turns out false."),
                new("validates", "incoming", "feedback, lesson", "Evidence for or against it."),
            ],
            ["Statement.", "How to find out.", "Who finds out."],
            ["Build on it only once it is confirmed, or record a decision that accepts the risk."],
            """
            {"statement":"Most WhatsApp customers are willing to pay by card online.","source":"Conversations with regular customers","confidence":"medium","howToValidate":"Ask 20 WhatsApp customers whether they would pay online when ordering.","validationOwner":"Shop owner","dueDate":"2027-01-31","status":"unvalidated","facets":{"priority":"must","confidence":"medium"}}
            """),

        new("requirements.functional", Version, "Functional requirement", Requirements, "REQ",
            "One observable behaviour of the product, with the criteria that prove it works.",
            "How fast, reliable or secure something must be (use a quality requirement), or a limit set from outside (use a constraint).",
            [
                F("description", "Description", "What the product does, in the user's words. One behaviour per requirement.", TemplateInput.LongText,
                    "A customer can order a custom cake for a chosen date.", required: true),
                F("acceptanceCriteria", "Acceptance criteria",
                    "Testable statements that prove the behaviour works. \"Given ..., when ..., then ...\" works well.",
                    TemplateInput.Table,
                    new JsonArray(new JsonObject { ["id"] = "AC-1", ["statement"] = "Given an available date, when I order, then I get a confirmation." }),
                    required: true,
                    columns:
                    [
                        F("id", "Id", "A short id such as AC-1.", TemplateInput.Text, "AC-1", required: true),
                        F("statement", "Criterion", "One observable, testable statement.", TemplateInput.LongText,
                            "Given an available date, when I order, then I get a confirmation.", required: true),
                    ]),
                F("story", "User story", "The requirement as a user story, if that helps.", TemplateInput.Group,
                    new JsonObject { ["asA"] = "customer", ["iWant"] = "to order a custom cake online", ["soThat"] = "I don't have to call the shop" },
                    columns:
                    [
                        F("asA", "As a", "Who wants it.", TemplateInput.Text, "customer"),
                        F("iWant", "I want", "What they want to do.", TemplateInput.Text, "to order a custom cake online"),
                        F("soThat", "So that", "Why.", TemplateInput.Text, "I don't have to call the shop"),
                    ]),
                F("errorCases", "Error cases", "What happens when things go wrong: invalid input, a failed payment, no connection.",
                    TemplateInput.Table,
                    new JsonArray(new JsonObject { ["situation"] = "Payment is declined", ["expected"] = "The order is held for 30 minutes so the customer can pay another way, then released." }),
                    columns:
                    [
                        F("situation", "Situation", "What goes wrong.", TemplateInput.Text, "Payment is declined", required: true),
                        F("expected", "Expected behaviour", "What the product does then.", TemplateInput.LongText,
                            "The order is held for 30 minutes so the customer can pay another way, then released.", required: true),
                    ]),
                F("priority", "Priority (older form)", "Free-text priority kept from version 1.0. Prefer Facets, Priority.", TemplateInput.Text, "must"),
                F("rationale", "Rationale", "Why the behaviour is needed.", TemplateInput.LongText, "Most custom-cake requests arrive by WhatsApp today."),
                F("source", "Source", "Where it came from: a stakeholder, a regulation, a feedback item.", TemplateInput.Text, "Shop owner interview"),
            ],
            [
                "Describes one behaviour.",
                "Each criterion is observable and testable; no vague words such as fast, easy or user-friendly.",
                "Error cases are covered.",
                "Has a priority in its facets.",
            ],
            [
                new("contributes_to", "outgoing", "goal", "The goal it moves forward."),
                new("serves", "outgoing", "persona", "Who it is for."),
                new("satisfies", "incoming", "component, interface, screen, flow, state machine, data store, decision, technical specification", "The parts of the design that meet it."),
                new("verifies", "incoming", "test case", "The tests that prove it works."),
                new("validates", "incoming", "feedback, lesson", "What people said or experienced about it."),
                new("refines", "outgoing", "functional requirement", "A broader requirement it spells out."),
            ],
            ["Description.", "At least one testable acceptance criterion.", "Priority set.", "Contributes to a goal, or serves a persona."],
            [
                "Everything needed to decide.",
                "Satisfied by a component, screen or flow.",
                "Error cases recorded.",
                "Verified by a test case.",
                "No blocking question still open, and no unresolved conflict.",
            ],
            """
            {"description":"A customer can order a custom cake for a chosen date.","acceptanceCriteria":[{"id":"AC-1","statement":"Given an available date, when I order, then I get a confirmation."},{"id":"AC-2","statement":"Given a date less than two days away, when I choose it, then I am told the earliest date I can order for."}],"story":{"asA":"customer","iWant":"to order a custom cake online","soThat":"I don't have to call the shop"},"errorCases":[{"situation":"Payment is declined","expected":"The order is held for 30 minutes so the customer can pay another way, then released."}],"rationale":"Most custom-cake requests arrive by WhatsApp today.","source":"Shop owner interview","facets":{"priority":"must","value":"high","effort":"M","confidence":"high"}}
            """),

        new("requirements.nonfunctional", Version, "Quality requirement", Requirements, "NFR",
            "A measurable quality the product must reach: speed, availability, accessibility, security and the like.",
            "A behaviour (use a functional requirement). If you cannot put a number on it, it is not ready yet.",
            [
                F("statement", "Statement", "The quality, in one sentence.", TemplateInput.LongText,
                    "Order confirmation appears quickly even at the Saturday peak.", required: true),
                F("qualityAttribute", "Quality characteristic",
                    "Which ISO/IEC 25010 characteristic it belongs to: functional suitability, performance efficiency, compatibility, interaction capability, reliability, security, maintainability, flexibility or safety.",
                    TemplateInput.Text, "performance efficiency", required: true),
                F("metric", "Metric", "What is measured, how it is aggregated, and its unit.", TemplateInput.Group,
                    new JsonObject { ["name"] = "order confirmation time", ["aggregation"] = "p95", ["unit"] = "ms" }, required: true,
                    columns:
                    [
                        F("name", "Measure", "What is measured.", TemplateInput.Text, "order confirmation time", required: true),
                        F("aggregation", "Aggregation", "How values are combined: p95, average, maximum, rate.", TemplateInput.Text, "p95", required: true),
                        F("unit", "Unit", "The unit of the measure.", TemplateInput.Text, "ms", required: true),
                    ]),
                F("target", "Target", "The threshold to meet.", TemplateInput.Group,
                    new JsonObject { ["operator"] = "lte", ["value"] = 800 }, required: true,
                    columns:
                    [
                        F("operator", "Comparison", "lt, lte, eq, gte, gt or neq.", TemplateInput.Choice, "lte", required: true,
                            choices: ["lt", "lte", "eq", "gte", "gt", "neq"]),
                        F("value", "Value", "The number (or text) to compare with.", TemplateInput.Number, 800, required: true),
                    ]),
                F("condition", "Condition", "When the target applies: the workload and the environment.", TemplateInput.Group,
                    new JsonObject { ["workload"] = "50 orders a minute", ["environment"] = "production" }, required: true,
                    columns:
                    [
                        F("workload", "Workload", "The load or situation.", TemplateInput.Text, "50 orders a minute", required: true),
                        F("environment", "Environment", "Where it is measured.", TemplateInput.Text, "production", required: true),
                    ]),
                F("verificationMethod", "How it is checked", "The test, measurement or review that proves it.", TemplateInput.LongText,
                    "Load test in staging before each release.", required: true),
                F("scenario", "Scenario", "The quality as a scenario: what happens, where, and what response is acceptable.", TemplateInput.Group,
                    new JsonObject { ["source"] = "Customers", ["stimulus"] = "place orders at the Saturday peak", ["environment"] = "normal operation", ["response"] = "each order is confirmed", ["responseMeasure"] = "95% within 800 ms" },
                    columns:
                    [
                        F("source", "Source", "Who or what causes it.", TemplateInput.Text, "Customers"),
                        F("stimulus", "Stimulus", "What happens.", TemplateInput.Text, "place orders at the Saturday peak"),
                        F("environment", "Environment", "Under which conditions.", TemplateInput.Text, "normal operation"),
                        F("response", "Response", "What the product does.", TemplateInput.Text, "each order is confirmed"),
                        F("responseMeasure", "Response measure", "How the response is judged.", TemplateInput.Text, "95% within 800 ms"),
                    ]),
                F("evidencePolicy", "Evidence", "What evidence is kept that it was met.", TemplateInput.Text, "Load test report attached to each release"),
                F("owner", "Owner", "Who answers for it.", TemplateInput.Text, "Tech lead"),
                F("rationale", "Rationale", "Why this level matters.", TemplateInput.LongText, "Slow confirmation makes customers order twice."),
                F("source", "Source", "Where it came from.", TemplateInput.Text, "Shop owner"),
            ],
            ["Has a number, a unit and a condition.", "Says how it will be checked.", "Names the ISO 25010 characteristic."],
            [
                new("governs", "outgoing", "component, interface, data store, screen, flow, entity", "What must reach it."),
                new("satisfies", "incoming", "component, decision, technical specification", "What meets it."),
                new("verifies", "incoming", "test case", "The tests that measure it."),
                new("contributes_to", "outgoing", "goal", "The goal it moves forward."),
            ],
            ["A measurable target with unit and condition.", "The quality characteristic."],
            ["Everything needed to decide.", "A verification method.", "Governs the components it constrains."],
            """
            {"statement":"Order confirmation appears quickly even at the Saturday peak.","qualityAttribute":"performance efficiency","metric":{"name":"order confirmation time","aggregation":"p95","unit":"ms"},"target":{"operator":"lte","value":800},"condition":{"workload":"50 orders a minute","environment":"production"},"verificationMethod":"Load test in staging before each release.","scenario":{"source":"Customers","stimulus":"place orders at the Saturday peak","environment":"normal operation","response":"each order is confirmed","responseMeasure":"95% within 800 ms"},"owner":"Tech lead","facets":{"priority":"should","value":"medium","effort":"S"}}
            """),

        new("requirements.constraint", Version, "Constraint", Requirements, "CON",
            "A limit the design must respect, set from outside: law, budget, platform, deadline, organisation.",
            "A behaviour or quality you chose (use a requirement), or a choice you made (use a decision).",
            [
                F("constraintType", "Kind",
                    "technical, legal, regulatory, business, organisational, schedule, budget or platform.", TemplateInput.Text,
                    "regulatory", required: true),
                F("statement", "Constraint", "The limit, stated precisely.", TemplateInput.LongText,
                    "Card data must never be stored on our servers.", required: true),
                F("rationale", "Rationale", "Why the limit exists.", TemplateInput.LongText, "Storing card data brings the full card-security audit into scope."),
                F("scope", "Applies to", "Which parts of the product it limits.", TemplateInput.Text, "Checkout and payment"),
                F("source", "Source", "Where it comes from: a law and clause, a contract, a budget line.", TemplateInput.Text, "PCI DSS v4.0"),
            ],
            ["States the limit precisely.", "Names its source.", "Says what it applies to."],
            [
                new("governs", "outgoing", "component, interface, data store, screen, flow, entity", "What must stay within it."),
                new("satisfies", "incoming", "component, interface, decision, technical specification", "The parts of the design that respect it."),
                new("derived_from", "incoming", "business rule, functional requirement, decision", "What exists because of it."),
                new("verifies", "incoming", "test case", "The tests that prove it is respected."),
            ],
            ["Kind.", "Statement.", "Source."],
            ["Governs the parts of the design it limits."],
            """
            {"constraintType":"regulatory","statement":"Card data must never be stored on our servers.","rationale":"Storing card data brings the full card-security audit into scope.","scope":"Checkout and payment","source":"PCI DSS v4.0","facets":{"priority":"must"}}
            """),

        new("architecture.decision", Version, "Decision", Decisions, "ADR",
            "A significant choice, the options that were weighed, and why one was chosen.",
            "A technology choice the specification catalogue covers (framework, database, API style): decide those as specifications.",
            [
                F("context", "Context", "The situation and the forces that make a choice necessary.", TemplateInput.LongText,
                    "Customers must pay online, and card data must never be stored on our servers.", required: true),
                F("decision", "Decision", "What was decided, in one or two sentences.", TemplateInput.LongText,
                    "Use the payment provider's hosted payment page.", required: true),
                F("criteria", "Criteria", "What the options were judged on, with relative weights.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["name"] = "Time to ship", ["weight"] = 3 }),
                    columns:
                    [
                        F("name", "Criterion", "One thing the options are judged on.", TemplateInput.Text, "Time to ship", required: true),
                        F("weight", "Weight", "How much it counts, relative to the others.", TemplateInput.Number, 3),
                    ]),
                F("options", "Options", "The options weighed, with their pros and cons.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["option"] = "Hosted payment page", ["pros"] = A("Fastest to ship", "No card data on our servers"), ["cons"] = A("Less control over the look") }),
                    columns:
                    [
                        F("option", "Option", "The option.", TemplateInput.Text, "Hosted payment page", required: true),
                        F("pros", "Pros", "What speaks for it, one per line.", TemplateInput.List, A("Fastest to ship")),
                        F("cons", "Cons", "What speaks against it, one per line.", TemplateInput.List, A("Less control over the look")),
                        F("score", "Score", "Its score against the criteria, if scored.", TemplateInput.Number, 8),
                    ]),
                F("chosenOption", "Chosen option", "Which option was chosen.", TemplateInput.Text, "Hosted payment page"),
                F("alternatives", "Alternatives (older form)", "Other options, one per line, kept from version 1.0. Prefer Options.", TemplateInput.List,
                    A("Payment form in the app")),
                F("consequences", "Consequences", "What follows from the decision, good and bad, one per line.", TemplateInput.List,
                    A("Checkout leaves our site for a moment", "No card-security audit of our servers")),
                F("status", "Status", "proposed, accepted, deprecated or superseded.", TemplateInput.Text, "accepted"),
                F("reversibility", "Reversibility", "How hard it would be to undo. One-way decisions deserve the most care.",
                    TemplateInput.Choice, "costly", choices: ["easy", "costly", "one-way"]),
                F("reviewBy", "Review by", "When to look at it again (YYYY-MM-DD).", TemplateInput.Date, "2027-12-31"),
                F("confirmation", "Confirmation", "How you will check the decision is being followed.", TemplateInput.LongText,
                    "Code review rejects any form field that collects a card number."),
            ],
            [
                "States the context and the forces.",
                "At least two options, with pros and cons.",
                "The criteria are explicit.",
                "Says how reversible it is.",
                "The consequences include the downsides.",
            ],
            [
                new("satisfies", "outgoing", "functional requirement, quality requirement, constraint", "The requirements the decision meets."),
                new("governs", "outgoing", "component, interface, data store, screen, flow, entity", "What must follow it."),
                new("resolves", "outgoing", "open question", "The question it settles."),
                new("mitigates", "outgoing", "risk", "A risk it makes smaller."),
                new("supersedes", "outgoing", "decision", "The decision it replaces."),
                new("conflicts_with", "outgoing", "any item", "What it cannot coexist with, until resolved."),
            ],
            ["Context.", "At least two options with pros and cons.", "Criteria."],
            ["Status accepted.", "Resolves its question, or governs what it applies to."],
            """
            {"context":"Customers must pay online, and card data must never be stored on our servers.","decision":"Use the payment provider's hosted payment page.","criteria":[{"name":"Time to ship","weight":3},{"name":"Card-security scope","weight":5}],"options":[{"option":"Hosted payment page","pros":["Fastest to ship","No card data on our servers"],"cons":["Less control over the look"],"score":8},{"option":"Payment form in the app","pros":["Full control over the look"],"cons":["Card data passes through our servers","Yearly card-security audit"],"score":4}],"chosenOption":"Hosted payment page","consequences":["Checkout leaves our site for a moment","No card-security audit of our servers"],"status":"accepted","reversibility":"costly","confirmation":"Code review rejects any form field that collects a card number.","facets":{"priority":"must","confidence":"high"}}
            """),

        new("architecture.component", Version, "Component", Architecture, "CMP",
            "A part of the product that runs or ships: an app, a service, a function, a worker, a library, firmware.",
            "A system someone else runs that you only call (use an external system), or the place data lives (use a data store).",
            [
                F("name", "Name", "The component's name, as people call it.", TemplateInput.Text, "Order service", required: true),
                F("responsibility", "Responsibility", "What it is responsible for, and what it is not.", TemplateInput.LongText,
                    "Takes and stores cake orders and their schedule. Does not take payments.", required: true),
                F("kind", "Kind", "What sort of part it is.", TemplateInput.Choice, "service",
                    choices: ["web app", "mobile app", "desktop app", "command line", "library or SDK", "service", "function", "worker",
                        "gateway", "database", "message broker", "firmware", "other"]),
                F("technologyReference", "Technology", "The main technology, or the specification that fixes it.", TemplateInput.Text, "ASP.NET Core"),
                F("statefulness", "State", "Whether it keeps state between requests.", TemplateInput.Choice, "stateless", choices: ["stateless", "stateful"]),
                F("scaling", "Scaling", "How it grows with load.", TemplateInput.Text, "Two instances behind the load balancer"),
                F("interfaces", "Interfaces", "Interfaces it offers or uses, by key or name, one per line.", TemplateInput.List, A("API-ORDERS")),
                F("dependencies", "Dependencies", "What it needs in order to work, by key or name. Prefer relations.", TemplateInput.List, A("CMP-DB")),
            ],
            ["Has one clear responsibility.", "Kind and technology are set.", "The interfaces and data it needs are named."],
            [
                new("satisfies", "outgoing", "functional requirement, quality requirement, constraint", "The requirements it meets."),
                new("exposes", "outgoing", "interface", "The interfaces it offers."),
                new("uses", "outgoing", "component, interface, external system, data store", "What it calls while running."),
                new("implements", "outgoing", "interface, technical specification, state machine", "Contracts and lifecycles it carries out."),
                new("reads", "outgoing", "entity, data store", "Data it uses."),
                new("writes", "outgoing", "entity, data store", "Data it changes."),
                new("runs_on", "outgoing", "deployment node, environment", "Where it runs."),
                new("contains", "outgoing", "component", "Its parts."),
                new("governs", "incoming", "decision, constraint, quality requirement, technical specification, business rule", "What must be followed when building it."),
            ],
            ["Name.", "Responsibility.", "Kind."],
            [
                "Technology set, or a specification that governs it.",
                "The interfaces it exposes and uses recorded.",
                "The data it reads and writes recorded.",
                "Where it runs recorded.",
                "The decisions that govern it accepted.",
            ],
            """
            {"name":"Order service","responsibility":"Takes and stores cake orders and their schedule. Does not take payments.","kind":"service","technologyReference":"ASP.NET Core","statefulness":"stateless","scaling":"Two instances behind the load balancer","interfaces":["API-ORDERS"],"dependencies":["CMP-DB"],"facets":{"priority":"must","effort":"L"}}
            """),

        new("architecture.interface", Version, "Interface", Architecture, "API",
            "A contract between components or systems: REST, GraphQL, gRPC, a message topic, an SDK, a command line, a file format, a hardware bus.",
            "The component behind the contract: use a component.",
            [
                F("protocol", "Protocol", "How it is called: REST over HTTPS, gRPC, a message topic, a command line, I2C.", TemplateInput.Text,
                    "REST over HTTPS", required: true),
                F("operationDetails", "Operations", "Each operation with its input, output and errors.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["name"] = "POST /orders", ["input"] = "cake, size, flavour, date", ["output"] = "order id and status", ["errors"] = "400 invalid date, 409 slot taken" }),
                    columns:
                    [
                        F("name", "Operation", "The operation's name or path.", TemplateInput.Text, "POST /orders", required: true),
                        F("input", "Input", "What it takes.", TemplateInput.Text, "cake, size, flavour, date"),
                        F("output", "Output", "What it returns.", TemplateInput.Text, "order id and status"),
                        F("errors", "Errors", "The errors it can return, and when.", TemplateInput.Text, "400 invalid date, 409 slot taken"),
                    ]),
                F("operations", "Operation names (older form)", "Operation names, one per line, kept from version 1.0. Prefer Operations.",
                    TemplateInput.List, A("POST /orders")),
                F("authentication", "Authentication", "Who may call it and how they prove it.", TemplateInput.Text, "Customer session token"),
                F("rateLimits", "Rate limits", "Limits on calls.", TemplateInput.Text, "10 orders a minute per customer"),
                F("idempotency", "Retries", "Which operations can safely be retried, and how duplicates are detected.", TemplateInput.Text,
                    "POST /orders takes an Idempotency-Key header"),
                F("schemaReference", "Contract file", "Where the full contract lives, such as an OpenAPI file.", TemplateInput.Text, "api/orders.yaml"),
                F("version", "Version", "The contract's current version.", TemplateInput.Text, "1"),
                F("versioningPolicy", "Versioning", "How changes are versioned and how long old versions are kept.", TemplateInput.Text,
                    "Breaking changes get a new major version; the previous one is kept for six months"),
                F("owner", "Owner", "Who owns the contract.", TemplateInput.Text, "Order team"),
            ],
            ["Every operation has input, output and errors.", "Authentication is stated.", "Versioning and compatibility are stated."],
            [
                new("exposes", "incoming", "component, external system", "What offers it."),
                new("uses", "incoming", "component", "What calls it."),
                new("satisfies", "outgoing", "functional requirement, quality requirement, constraint", "The requirements it meets."),
                new("grants", "incoming", "role", "Who may call it."),
                new("verifies", "incoming", "test case", "The tests that prove the contract."),
                new("supersedes", "outgoing", "interface", "The version it replaces."),
            ],
            ["Protocol.", "Operations named."],
            ["Every operation has input, output and errors.", "Authentication.", "Versioning.", "Verified by a test case."],
            """
            {"protocol":"REST over HTTPS","operationDetails":[{"name":"POST /orders","input":"cake, size, flavour, date","output":"order id and status","errors":"400 invalid date, 409 slot taken"},{"name":"GET /orders/{id}","input":"order id","output":"order and status","errors":"404 not found"}],"authentication":"Customer session token","rateLimits":"10 orders a minute per customer","idempotency":"POST /orders takes an Idempotency-Key header","schemaReference":"api/orders.yaml","version":"1","versioningPolicy":"Breaking changes get a new major version; the previous one is kept for six months","owner":"Order team","facets":{"priority":"must","effort":"M"}}
            """),

        new("specification.technical", Version, "Technical specification", Architecture, "SPEC",
            "Detailed rules a part must follow, including crosscutting concerns: security, logging, errors, internationalisation, data retention.",
            "A one-off choice and its reasons: use a decision.",
            [
                F("purpose", "Purpose", "What the rules are for.", TemplateInput.LongText, "Keep logs useful without leaking personal data.", required: true),
                F("concern", "Concern", "The crosscutting concern it covers, if any.", TemplateInput.Choice, "logging and monitoring",
                    choices: ["security", "logging and monitoring", "error handling", "internationalisation", "accessibility",
                        "data retention", "performance", "coding conventions", "other"]),
                F("scope", "Applies to", "Which parts must follow it.", TemplateInput.Text, "All services"),
                F("normativeContent", "Rules", "The rules themselves, written so they can be checked. Use must, should and may.", TemplateInput.LongText,
                    "Logs must not contain names, phone numbers or addresses. Every request must log a correlation id.", required: true),
                F("references", "References", "Standards or documents it relies on, one per line.", TemplateInput.List, A("OWASP Logging Cheat Sheet")),
            ],
            ["Rules use must, should and may.", "Each rule can be checked.", "The scope is clear."],
            [
                new("governs", "outgoing", "component, interface, data store, screen, flow, entity", "What must follow it."),
                new("satisfies", "outgoing", "functional requirement, quality requirement, constraint", "The requirements it meets."),
                new("implements", "incoming", "component", "What carries it out."),
                new("protects", "outgoing", "entity, data store, component", "What it guards, for a security specification."),
                new("supersedes", "outgoing", "technical specification", "The specification it replaces."),
            ],
            ["Purpose.", "Rules."],
            ["Governs the components it is for, or is implemented by them.", "Every rule can be checked."],
            """
            {"purpose":"Keep logs useful without leaking personal data.","concern":"logging and monitoring","scope":"All services","normativeContent":"Logs must not contain names, phone numbers or addresses. Every request must log a correlation id.","references":["OWASP Logging Cheat Sheet"],"facets":{"priority":"should"}}
            """),

        new("governance.risk", Version, "Risk", Quality, "RISK",
            "Something uncertain that would hurt if it happened.",
            "Something that has already happened (an incident) or a limit you must live with (a constraint).",
            [
                F("description", "Risk", "What could happen, and what it would cost.", TemplateInput.LongText,
                    "Two customers book the last slot for the same day.", required: true),
                F("category", "Category", "What kind of risk it is.", TemplateInput.Choice, "product",
                    choices: ["product", "technical", "security", "legal", "schedule", "cost", "safety"]),
                F("cause", "Cause", "Why it could happen.", TemplateInput.LongText, "Slots are checked when the order form opens, not when it is submitted."),
                F("likelihood", "Likelihood", "How likely: low, medium or high.", TemplateInput.Text, "medium"),
                F("impact", "Impact", "How bad it would be: low, medium or high.", TemplateInput.Text, "high"),
                F("response", "Response", "What to do about it.", TemplateInput.Choice, "reduce", choices: ["avoid", "reduce", "transfer", "accept"]),
                F("mitigation", "Mitigation", "What reduces the likelihood or the impact.", TemplateInput.LongText,
                    "Reserve the slot when the order is submitted, inside one transaction."),
                F("earlyWarning", "Early warning", "The sign that it is starting to happen.", TemplateInput.Text, "Two orders for one slot in the daily report"),
                F("owner", "Owner", "Who watches it.", TemplateInput.Text, "Tech lead"),
                F("status", "Status", "open, mitigated, accepted or closed.", TemplateInput.Text, "open"),
            ],
            ["Says what could happen and why.", "Likelihood and impact are rated.", "Has a response and an owner.", "Has an early warning sign."],
            [
                new("threatens", "outgoing", "any item", "What it would harm."),
                new("mitigates", "incoming", "decision, functional requirement, quality requirement, constraint, component, test case", "What makes it smaller."),
            ],
            ["Risk described.", "Likelihood and impact.", "A response."],
            ["A mitigation recorded and owned."],
            """
            {"description":"Two customers book the last slot for the same day.","category":"product","cause":"Slots are checked when the order form opens, not when it is submitted.","likelihood":"medium","impact":"high","response":"reduce","mitigation":"Reserve the slot when the order is submitted, inside one transaction.","earlyWarning":"Two orders for one slot in the daily report","owner":"Tech lead","status":"open","facets":{"priority":"must"}}
            """),

        new("delivery.release", Version, "Release", Delivery, "REL",
            "A version that ships a set of changes.",
            "A deployment to one environment: use a deployment record.",
            [
                F("version", "Version", "The release's version, in the project's scheme.", TemplateInput.Text, "1.0.0", required: true),
                F("scope", "Scope", "What is in this release.", TemplateInput.LongText, "Online ordering of custom cakes, with card payment."),
                F("releaseDate", "Release date", "When it ships (YYYY-MM-DD).", TemplateInput.Date, "2027-03-01"),
                F("notesRef", "Release notes", "Where the release notes are.", TemplateInput.Text, "docs/releases/1.0.0.md"),
                F("approvalRefs", "Approvals", "References to the approvals it needs, one per line.", TemplateInput.List, A("Owner sign-off")),
            ],
            ["The version follows the project's scheme.", "The scope lists what is in.", "Release notes are linked."],
            [
                new("references", "outgoing", "functional requirement, quality requirement, constraint, component", "What it ships."),
                new("supersedes", "outgoing", "release", "The release before it."),
                new("references", "incoming", "deployment", "Where it has been deployed."),
            ],
            ["Version.", "Scope."],
            ["Linked to the requirements it ships."],
            """
            {"version":"1.0.0","scope":"Online ordering of custom cakes, with card payment.","releaseDate":"2027-03-01","notesRef":"docs/releases/1.0.0.md","approvalRefs":["Owner sign-off"],"facets":{"priority":"must"}}
            """),

        new("delivery.deployment", Version, "Deployment", Delivery, "DEP",
            "A record that a release reached an environment.",
            "Planning what ships: use a release.",
            [
                F("releaseRef", "Release", "The release that was deployed, by key or version.", TemplateInput.Text, "1.0.0", required: true),
                F("environment", "Environment", "Where it was deployed.", TemplateInput.Text, "production", required: true),
                F("providerRef", "Provider reference", "The deployment's id at the hosting provider or CI system.", TemplateInput.Text, "run 151"),
                F("status", "Status", "succeeded, failed or rolled back.", TemplateInput.Text, "succeeded"),
                F("timestamp", "When", "When it happened (ISO 8601).", TemplateInput.Text, "2027-03-01T10:00:00Z"),
            ],
            ["Names the release and the environment.", "Has a status and a time."],
            [new("references", "outgoing", "release, environment", "What was deployed, and where.")],
            ["Release and environment named."],
            ["A deployment is a record, not something to build."],
            """
            {"releaseRef":"1.0.0","environment":"production","providerRef":"run 151","status":"succeeded","timestamp":"2027-03-01T10:00:00Z"}
            """),

        new("operation.incident", Version, "Incident", Delivery, "INC",
            "Something that went wrong in operation and affected users or the business.",
            "A possible future problem: use a risk.",
            [
                F("severity", "Severity", "How serious it was: critical, major or minor.", TemplateInput.Text, "major", required: true),
                F("summary", "Summary", "What happened, for whom, and for how long.", TemplateInput.LongText,
                    "Checkout failed for 40 minutes on Saturday morning.", required: true),
                F("affectedService", "Affected service", "Which part or service was affected.", TemplateInput.Text, "Order service"),
                F("impact", "Impact", "What it cost users or the business.", TemplateInput.LongText, "About 25 orders were lost or taken by phone."),
                F("resolutionRef", "Resolution", "Where the fix or the post-incident review is.", TemplateInput.Text, "LES-PAYMENT-TIMEOUT"),
            ],
            ["Severity and impact are stated.", "The affected service is named.", "The resolution is linked once known."],
            [
                new("references", "outgoing", "component, interface, external system", "What it happened to."),
                new("derived_from", "incoming", "lesson, risk, technical specification", "What came out of it."),
            ],
            ["Severity.", "Summary."],
            ["An incident is a record; follow-up work comes from the lessons and requirements derived from it."],
            """
            {"severity":"major","summary":"Checkout failed for 40 minutes on Saturday morning.","affectedService":"Order service","impact":"About 25 orders were lost or taken by phone.","resolutionRef":"LES-PAYMENT-TIMEOUT"}
            """),

        new("learning.lesson", Version, "Lesson", Delivery, "LES",
            "What was learned, and why it matters for future work.",
            "A rule to follow from now on: write it as a technical specification or a decision, and link the lesson.",
            [
                F("topic", "Topic", "What it is about.", TemplateInput.Text, "Payment provider time-outs", required: true),
                F("audience", "For", "Who should know it.", TemplateInput.Text, "Developers"),
                F("explanation", "What we learned", "The lesson, with enough context to act on it.", TemplateInput.LongText,
                    "The provider's default time-out is 10 seconds; at peak, our retries doubled the load.", required: true),
                F("learningObjectives", "So that", "What someone should be able to do after reading it, one per line.", TemplateInput.List,
                    A("Set an explicit time-out on every payment call")),
                F("sourceRefs", "Sources", "Incidents, reviews or documents it comes from, one per line.", TemplateInput.List, A("INC-CHECKOUT-SAT")),
            ],
            ["Says what happened and what to do differently.", "Names who should know it."],
            [
                new("validates", "outgoing", "goal, assumption, persona, functional requirement, quality requirement, constraint", "What it confirms or contradicts."),
                new("derived_from", "outgoing", "incident", "Where it was learned."),
            ],
            ["Topic.", "What was learned."],
            ["A lesson is a record; changes come from the requirements or specifications it leads to."],
            """
            {"topic":"Payment provider time-outs","audience":"Developers","explanation":"The provider's default time-out is 10 seconds; at peak, our retries doubled the load.","learningObjectives":["Set an explicit time-out on every payment call"],"sourceRefs":["INC-CHECKOUT-SAT"]}
            """),

        new("experience.feedback", Version, "Feedback", Experience, "FB",
            "What a user or stakeholder said about the product or the design.",
            "A decision about what to do with it: record the decision, and link the feedback.",
            [
                F("source", "From", "Who said it, or where it came from.", TemplateInput.Text, "Customer interview", required: true),
                F("audience", "About", "Which users or part of the product it concerns.", TemplateInput.Text, "Customers ordering on mobile"),
                F("category", "Category", "bug, idea, praise, complaint or question.", TemplateInput.Text, "idea"),
                F("summary", "Summary", "What was said, as close to their words as possible.", TemplateInput.LongText,
                    "I'd like to save my favourite cake so I can reorder it in one tap.", required: true),
                F("disposition", "What happens next", "accepted, planned, declined or needs discussion.", TemplateInput.Text, "planned"),
                F("relatedItemRefs", "Related items", "Keys of the items it concerns, one per line.", TemplateInput.List, A("REQ-ORDER")),
            ],
            ["Close to the person's words.", "Says what happens next."],
            [new("validates", "outgoing", "goal, assumption, persona, functional requirement, quality requirement, constraint", "What it confirms or contradicts.")],
            ["Source.", "Summary."],
            ["Feedback is a record; changes come from the requirements it leads to."],
            """
            {"source":"Customer interview","audience":"Customers ordering on mobile","category":"idea","summary":"I'd like to save my favourite cake so I can reorder it in one tap.","disposition":"planned","relatedItemRefs":["REQ-ORDER"]}
            """),
    ];

    /// <summary>Every template, by category, the existing types of a category before its newer ones.</summary>
    public static IReadOnlyList<KnowledgeTemplate> All { get; } =
        Enriched.Concat(CoreKnowledgeTemplates.All).OrderBy(template => TemplateCategories.OrderOf(template.Category)).ToArray();

    public static KnowledgeTemplate? Find(string typeId) =>
        All.FirstOrDefault(template => string.Equals(template.TypeId, typeId, StringComparison.Ordinal));
}
