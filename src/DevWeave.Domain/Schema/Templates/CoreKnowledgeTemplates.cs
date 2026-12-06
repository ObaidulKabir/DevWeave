using System.Text.Json.Nodes;
using static DevWeave.Domain.Schema.Templates.TemplateCategories;
using static DevWeave.Domain.Schema.Templates.TemplateParts;

namespace DevWeave.Domain.Schema.Templates;

/// <summary>
/// The types that, with the earlier ones, let a whole application be described without falling back to notes: who it
/// is for, the domain's words, things and rules, how it behaves, what people see, what it is built from, who may do
/// what and how it is checked. They start with a template, so version 1.0 of each schema comes from here.
/// </summary>
internal static class CoreKnowledgeTemplates
{
    public const string Version = "1.0";

    public static IReadOnlyList<KnowledgeTemplate> All { get; } =
    [
        // ---- Strategy and scope ----

        new("strategy.vision", Version, "Product vision", Strategy, "VIS",
            "The one-page statement of the product: whose problem it solves, how, and what is in and out of scope. One per application.",
            "A single outcome to reach (use a goal) or something to build (use a requirement).",
            [
                F("problem", "Problem", "The problem worth solving, from the point of view of the people who have it.", TemplateInput.LongText,
                    "Ordering a custom cake takes a phone call during baking hours, and details get lost.", required: true),
                F("targetUsers", "For whom", "The people it is for, most important first.", TemplateInput.LongText,
                    "Customers within 10 km who order a cake for an occasion; the shop's staff who take and bake those orders.", required: true),
                F("valueProposition", "What it offers", "What they get that they do not have today.", TemplateInput.LongText,
                    "Order and pay for a custom cake in five minutes, with the date confirmed on the spot.", required: true),
                F("inScope", "In scope", "What the product will do, one per line.", TemplateInput.List, A("Custom cake orders", "Online payment", "Pick-up dates")),
                F("outOfScope", "Out of scope", "What it will not do, so nobody assumes it, one per line.", TemplateInput.List, A("Delivery", "Wholesale orders")),
                F("successMeasures", "Success measures", "How you will know it worked: a measure, a target and a date, one per line.", TemplateInput.List,
                    A("30% of custom-cake orders placed online by June 2027")),
                F("alternatives", "Alternatives", "What people use today instead, one per line.", TemplateInput.List, A("Calling the shop", "WhatsApp messages")),
            ],
            ["Names the people and their problem before the solution.", "Says what is out of scope.", "Has at least one measure with a number and a date."],
            [new("contributes_to", "incoming", "goal", "The goals that make the vision concrete.")],
            ["Problem.", "For whom.", "What it offers.", "Scope, in and out."],
            ["A vision is not built directly. It is covered when its goals have requirements that are ready to build."],
            """
            {"problem":"Ordering a custom cake takes a phone call during baking hours, and details get lost.","targetUsers":"Customers within 10 km who order a cake for an occasion; the shop's staff who take and bake those orders.","valueProposition":"Order and pay for a custom cake in five minutes, with the date confirmed on the spot.","inScope":["Custom cake orders","Online payment","Pick-up dates"],"outOfScope":["Delivery","Wholesale orders"],"successMeasures":["30% of custom-cake orders placed online by June 2027"],"alternatives":["Calling the shop","WhatsApp messages"],"facets":{"priority":"must","value":"high"}}
            """),

        new("strategy.persona", Version, "Persona", Strategy, "PER",
            "A kind of person the design serves, described well enough to settle arguments about what they need.",
            "What that person is allowed to do in the product (use a role), or one customer's remark (use feedback).",
            [
                F("name", "Name", "A short name people will use in conversation.", TemplateInput.Text, "Busy parent", required: true),
                F("role", "Who they are", "Their part in the story, in one sentence.", TemplateInput.LongText,
                    "Orders a birthday cake two or three times a year, usually late in the evening.", required: true),
                F("goals", "Goals", "What they are trying to get done, one per line.", TemplateInput.List,
                    A("Have the right cake ready on the day", "Finish the order in one sitting"), required: true),
                F("painPoints", "Pain points", "What gets in their way today, one per line.", TemplateInput.List, A("The shop is closed when they have time")),
                F("context", "Context", "Where, when and on what device they use the product.", TemplateInput.LongText, "On a phone, one-handed, after the children are asleep."),
                F("skillsAndAccessibility", "Skills and accessibility", "What they know, and what the design must accommodate.", TemplateInput.LongText,
                    "Comfortable with online shopping; some use large text."),
                F("quote", "In their words", "Something they said that captures it.", TemplateInput.LongText, "I just want to know it will be there on Saturday."),
            ],
            ["Based on real people, or marked with low confidence.", "Goals are theirs, not the product's.", "Different enough from the other personas to change a decision."],
            [
                new("serves", "incoming", "goal, functional requirement, screen, flow", "What is designed for this person."),
                new("participates_in", "outgoing", "flow", "What they do."),
                new("holds", "outgoing", "role", "What they may do."),
                new("validates", "incoming", "feedback, lesson", "Where what you know about them comes from."),
            ],
            ["Who they are.", "At least one goal.", "Where the description comes from."],
            ["A persona is not built directly. It is served when a screen or flow covers each of its goals."],
            """
            {"name":"Busy parent","role":"Orders a birthday cake two or three times a year, usually late in the evening.","goals":["Have the right cake ready on the day","Finish the order in one sitting"],"painPoints":["The shop is closed when they have time"],"context":"On a phone, one-handed, after the children are asleep.","skillsAndAccessibility":"Comfortable with online shopping; some use large text.","quote":"I just want to know it will be there on Saturday.","facets":{"priority":"must","confidence":"high"}}
            """),

        // ---- Decisions ----

        new("governance.open-question", Version, "Open question", Decisions, "OQ",
            "Something that must be decided before the design can be finished, and has not been.",
            "A reviewer's question about one item (ask it on that item), or a choice already made (use a decision).",
            [
                F("question", "Question", "The question, answerable by a choice or a fact.", TemplateInput.LongText,
                    "Do we take full payment when the cake is ordered, or a deposit?", required: true),
                F("whyItMatters", "Why it matters", "What waits for the answer, or goes wrong without it.", TemplateInput.LongText,
                    "The checkout flow, the refund rules and the payment contract all depend on it.", required: true),
                F("options", "Options", "The answers being considered, one per line.", TemplateInput.List, A("Full payment", "30% deposit, the rest at pick-up")),
                F("blocking", "Blocking", "Whether work has to stop until it is answered.", TemplateInput.YesNo, true),
                F("status", "Status", "Where it stands.", TemplateInput.Choice, "open", choices: ["open", "answered", "deferred"]),
                F("answer", "Answer", "The answer, or the key of the decision that settled it.", TemplateInput.LongText, "Full payment: see ADR-PAYMENT-TIMING"),
            ],
            ["Can be answered by a choice or a fact.", "Says what depends on it.", "Someone owns finding the answer, by a date."],
            [
                new("resolves", "incoming", "decision", "The decision that settles it."),
                new("depends_on", "incoming", "any item", "What cannot be finished until it is answered."),
            ],
            ["Question.", "Why it matters.", "Owner and date in its facets."],
            ["Answered, with the decision recorded and linked."],
            """
            {"question":"Do we take full payment when the cake is ordered, or a deposit?","whyItMatters":"The checkout flow, the refund rules and the payment contract all depend on it.","options":["Full payment","30% deposit, the rest at pick-up"],"blocking":true,"status":"open","facets":{"priority":"must","owner":"Shop owner","dueBy":"2027-01-15"}}
            """),

        // ---- Domain ----

        new("domain.term", Version, "Term", BusinessDomain, "TERM",
            "A word with a precise meaning in this business, so people, screens and code all use it the same way.",
            "A thing the product keeps data about (use an entity); define the word here only if its meaning is disputed.",
            [
                F("term", "Term", "The word or phrase, as it should be used.", TemplateInput.Text, "Slot", required: true),
                F("definition", "Definition", "What it means here, precisely enough to settle a disagreement.", TemplateInput.LongText,
                    "One unit of baking capacity on one day. A two-tier cake takes two slots.", required: true),
                F("synonyms", "Also called", "Other words people use for it, one per line.", TemplateInput.List, A("Baking place")),
                F("examples", "Examples", "Uses that make the meaning clear, one per line.", TemplateInput.List, A("Saturday has 12 slots; 9 are taken")),
                F("notToBeConfusedWith", "Not to be confused with", "Similar words with another meaning, one per line.", TemplateInput.List,
                    A("Pick-up time: when the customer collects the cake")),
            ],
            ["One meaning only.", "Understandable without knowing the code.", "Says what it is not, if people mix it up."],
            [new("references", "incoming", "any item", "Items that use the word in this sense.")],
            ["Term.", "Definition."],
            ["Used in this sense in every requirement, screen and interface."],
            """
            {"term":"Slot","definition":"One unit of baking capacity on one day. A two-tier cake takes two slots.","synonyms":["Baking place"],"examples":["Saturday has 12 slots; 9 are taken"],"notToBeConfusedWith":["Pick-up time: when the customer collects the cake"]}
            """),

        new("domain.entity", Version, "Entity", BusinessDomain, "ENT",
            "A thing the product keeps data about: what it means, its attributes, and what must always be true of it.",
            "The database or file it is kept in (use a data store), or the shape of one message (use an interface).",
            [
                F("name", "Name", "The singular name.", TemplateInput.Text, "Order", required: true),
                F("description", "Description", "What one of them is, in the business's words.", TemplateInput.LongText,
                    "A customer's request for one custom cake on one date.", required: true),
                F("attributes", "Attributes", "The facts kept about it.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["name"] = "pickUpDate", ["type"] = "date", ["required"] = true, ["rules"] = "At least two days ahead" }),
                    required: true,
                    columns:
                    [
                        F("name", "Name", "The attribute's name.", TemplateInput.Text, "pickUpDate", required: true),
                        F("type", "Type", "What kind of value: text, whole number, money, date, yes or no, a code list, another entity.", TemplateInput.Text, "date", required: true),
                        F("required", "Always present", "Whether every one of them has it.", TemplateInput.YesNo, true),
                        F("unique", "Unique", "Whether no two may share the value.", TemplateInput.YesNo, false),
                        F("sensitive", "Sensitive", "Whether it is personal or confidential and needs protecting.", TemplateInput.YesNo, false),
                        F("rules", "Rules", "Limits on the value.", TemplateInput.Text, "At least two days ahead"),
                        F("description", "Meaning", "What it means, when the name does not say.", TemplateInput.Text, "The day the customer collects the cake"),
                    ]),
                F("identifier", "Identifier", "What tells one from another.", TemplateInput.Text, "orderNumber"),
                F("invariants", "Always true", "What must hold at all times, one per line.", TemplateInput.List, A("A confirmed order has been paid for")),
                F("associations", "Associations", "The other entities it is linked to.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["entity"] = "Customer", ["multiplicity"] = "many orders to one customer" }),
                    columns:
                    [
                        F("entity", "Entity", "The other entity.", TemplateInput.Text, "Customer", required: true),
                        F("multiplicity", "How many", "How many of each can be linked.", TemplateInput.Text, "many orders to one customer"),
                        F("description", "Meaning", "What the link means.", TemplateInput.Text, "Who placed it"),
                    ]),
                F("retention", "Retention", "How long it is kept, and what happens then.", TemplateInput.Text, "Seven years, then deleted"),
            ],
            ["Every attribute has a type.", "Something identifies it.", "Sensitive attributes are marked.", "The rules that must always hold are written down."],
            [
                new("stores", "incoming", "data store", "Where it is kept."),
                new("reads", "incoming", "component, flow, screen", "What uses it."),
                new("writes", "incoming", "component, flow, screen", "What changes it."),
                new("associates_with", "outgoing", "entity", "Entities it is linked to."),
                new("contains", "outgoing", "entity", "Entities that only exist as part of it."),
                new("governs", "incoming", "business rule, constraint, decision", "Rules it must follow."),
                new("grants", "incoming", "role", "Who may use it."),
            ],
            ["Description.", "Attributes named."],
            ["Every attribute typed.", "Identifier.", "What must always be true recorded.", "Stored in a data store."],
            """
            {"name":"Order","description":"A customer's request for one custom cake on one date.","attributes":[{"name":"orderNumber","type":"text","required":true,"unique":true},{"name":"pickUpDate","type":"date","required":true,"rules":"At least two days ahead"},{"name":"total","type":"money","required":true},{"name":"phone","type":"text","required":true,"sensitive":true,"description":"To reach the customer about the cake"}],"identifier":"orderNumber","invariants":["A confirmed order has been paid for"],"associations":[{"entity":"Customer","multiplicity":"many orders to one customer","description":"Who placed it"}],"retention":"Seven years, then deleted","facets":{"priority":"must"}}
            """),

        new("domain.business-rule", Version, "Business rule", BusinessDomain, "RULE",
            "A policy, limit or calculation the business imposes, whatever screens or code carry it out.",
            "What the product does for a user (use a functional requirement), or a limit on the design itself (use a constraint).",
            [
                F("statement", "Rule", "The rule, precise enough that two people apply it the same way.", TemplateInput.LongText,
                    "A cancelled order is refunded in full up to 48 hours before pick-up, and not at all after that.", required: true),
                F("kind", "Kind", "What sort of rule it is.", TemplateInput.Choice, "policy", choices: ["validation", "calculation", "policy", "authorisation", "inference"]),
                F("examples", "Examples", "Situations and the result the rule gives, including one at the edge.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["given"] = "Cancelled 49 hours before pick-up", ["then"] = "Full refund" }), required: true,
                    columns:
                    [
                        F("given", "Given", "The situation.", TemplateInput.LongText, "Cancelled 49 hours before pick-up", required: true),
                        F("then", "Then", "What the rule says happens.", TemplateInput.LongText, "Full refund", required: true),
                    ]),
                F("exceptions", "Exceptions", "When the rule does not apply, one per line.", TemplateInput.List, A("The shop cancels: always a full refund")),
                F("rationale", "Why", "Why the business has the rule.", TemplateInput.LongText, "Ingredients are bought two days ahead."),
                F("source", "Source", "Who decided it, or the document it comes from.", TemplateInput.Text, "Shop owner; terms of sale, section 4"),
            ],
            ["Two people would apply it the same way.", "Has an example at the edge of the rule.", "Names its exceptions and who decided it."],
            [
                new("governs", "outgoing", "component, interface, data store, screen, flow, entity", "What has to follow it."),
                new("satisfies", "incoming", "component, flow, screen, state machine", "What carries it out."),
                new("verifies", "incoming", "test case", "The tests that prove it."),
                new("derived_from", "outgoing", "constraint, decision", "Where it comes from."),
                new("conflicts_with", "outgoing", "business rule", "A rule it cannot coexist with, until resolved."),
            ],
            ["Rule.", "At least one example.", "Source."],
            ["An example at each edge.", "Exceptions recorded.", "Governs what has to follow it."],
            """
            {"statement":"A cancelled order is refunded in full up to 48 hours before pick-up, and not at all after that.","kind":"policy","examples":[{"given":"Cancelled 49 hours before pick-up","then":"Full refund"},{"given":"Cancelled 47 hours before pick-up","then":"No refund"}],"exceptions":["The shop cancels: always a full refund"],"rationale":"Ingredients are bought two days ahead.","source":"Shop owner; terms of sale, section 4","facets":{"priority":"must"}}
            """),

        new("domain.event", Version, "Domain event", BusinessDomain, "EVT",
            "Something that happened in the business that other parts react to, named in the past tense.",
            "A button press or a technical log entry, or the steps that follow it (use a flow).",
            [
                F("name", "Name", "What happened, in the past tense.", TemplateInput.Text, "Order confirmed", required: true),
                F("meaning", "Meaning", "What is now true that was not before.", TemplateInput.LongText,
                    "The order is paid for and its slot is taken.", required: true),
                F("trigger", "Caused by", "What makes it happen.", TemplateInput.LongText, "The payment provider reports the payment as settled."),
                F("payload", "Carries", "The facts it carries, so whoever reacts need not ask.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["name"] = "orderNumber", ["type"] = "text" }),
                    columns:
                    [
                        F("name", "Name", "The fact's name.", TemplateInput.Text, "orderNumber", required: true),
                        F("type", "Type", "What kind of value it is.", TemplateInput.Text, "text"),
                        F("description", "Meaning", "What it means, when the name does not say.", TemplateInput.Text, "The order that was confirmed"),
                    ]),
            ],
            ["Named in the past tense.", "Means something to the business, not only to the code.", "Carries what those who react need."],
            [
                new("emits", "incoming", "component, flow, external system", "What makes it happen."),
                new("reacts_to", "incoming", "component, flow, business rule", "What does something when it happens."),
                new("triggers", "outgoing", "flow, state machine", "What it sets off."),
            ],
            ["Name.", "Meaning."],
            ["What causes it recorded.", "What it carries recorded.", "What reacts to it linked."],
            """
            {"name":"Order confirmed","meaning":"The order is paid for and its slot is taken.","trigger":"The payment provider reports the payment as settled.","payload":[{"name":"orderNumber","type":"text","description":"The order that was confirmed"},{"name":"pickUpDate","type":"date"}]}
            """),

        // ---- Behaviour ----

        new("behaviour.state-machine", Version, "State machine", Behaviour, "SM",
            "The lifecycle of one thing: the states it can be in and what moves it from one to the next.",
            "Steps carried out by several people or parts (use a flow).",
            [
                F("subject", "Of what", "The thing whose lifecycle this is.", TemplateInput.Text, "Order", required: true),
                F("states", "States", "Every state it can be in.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["name"] = "Awaiting payment", ["meaning"] = "The slot is held for 30 minutes", ["initial"] = true }), required: true,
                    columns:
                    [
                        F("name", "State", "The state's name.", TemplateInput.Text, "Awaiting payment", required: true),
                        F("meaning", "Meaning", "What is true while it is in this state.", TemplateInput.LongText, "The slot is held for 30 minutes"),
                        F("initial", "Starts here", "Whether it begins in this state.", TemplateInput.YesNo, true),
                        F("final", "Ends here", "Whether nothing follows this state.", TemplateInput.YesNo, false),
                    ]),
                F("transitions", "Transitions", "What moves it from one state to another.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["from"] = "Awaiting payment", ["to"] = "Confirmed", ["event"] = "Payment settled" }), required: true,
                    columns:
                    [
                        F("from", "From", "The state it leaves.", TemplateInput.Text, "Awaiting payment", required: true),
                        F("to", "To", "The state it enters.", TemplateInput.Text, "Confirmed", required: true),
                        F("event", "When", "What causes the move.", TemplateInput.Text, "Payment settled", required: true),
                        F("guard", "Only if", "A condition that must hold.", TemplateInput.Text, "Within 30 minutes"),
                        F("action", "Then", "What is done as it moves.", TemplateInput.Text, "Send the confirmation"),
                    ]),
                F("invariants", "Always true", "What holds in every state, one per line.", TemplateInput.List, A("An order never returns to Awaiting payment")),
            ],
            ["One state to start in.", "Every state can be reached, and left unless it is an end.", "What happens on a time-out or failure is a transition too."],
            [
                new("depends_on", "outgoing", "entity", "The thing whose lifecycle it is."),
                new("satisfies", "outgoing", "functional requirement, business rule", "What it is there for."),
                new("implements", "incoming", "component", "What carries it out."),
                new("triggers", "incoming", "domain event, screen, flow", "What moves it from one state to another."),
                new("verifies", "incoming", "test case", "The tests that prove it."),
            ],
            ["States.", "Transitions."],
            ["A starting state.", "A cause for every transition.", "Time-outs and failures covered.", "Linked to its entity."],
            """
            {"subject":"Order","states":[{"name":"Awaiting payment","meaning":"The slot is held for 30 minutes","initial":true},{"name":"Confirmed","meaning":"Paid for, and the slot is taken"},{"name":"Collected","final":true},{"name":"Released","meaning":"Not paid in time; the slot is free again","final":true}],"transitions":[{"from":"Awaiting payment","to":"Confirmed","event":"Payment settled","guard":"Within 30 minutes","action":"Send the confirmation"},{"from":"Awaiting payment","to":"Released","event":"30 minutes pass without payment"},{"from":"Confirmed","to":"Collected","event":"Staff hand over the cake"}],"invariants":["An order never returns to Awaiting payment"],"facets":{"priority":"must"}}
            """),

        new("behaviour.flow", Version, "Flow", Behaviour, "FLOW",
            "Steps over time: a user flow, a sequence between parts at run time, a business process, a scheduled job or a batch.",
            "The states of one thing (use a state machine), or one observable behaviour (use a functional requirement).",
            [
                F("kind", "Kind", "What sort of flow it is.", TemplateInput.Choice, "user flow", required: true,
                    choices: ["user flow", "runtime sequence", "business process", "scheduled job", "batch"]),
                F("trigger", "Starts when", "What sets it off.", TemplateInput.LongText, "A customer presses Order on a cake.", required: true),
                F("participants", "Who takes part", "The people, components and systems involved, one per line.", TemplateInput.List,
                    A("Customer", "Order service", "Payment provider"), required: true),
                F("steps", "Steps", "What happens, in order.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["by"] = "Customer", ["action"] = "Chooses size, flavour and date" }), required: true,
                    columns:
                    [
                        F("by", "By", "Who or what does it.", TemplateInput.Text, "Customer", required: true),
                        F("action", "Does", "What is done.", TemplateInput.LongText, "Chooses size, flavour and date", required: true),
                        F("data", "Data", "What is passed on or changed.", TemplateInput.Text, "size, flavour, date"),
                        F("condition", "Only if", "When this step happens, if not always.", TemplateInput.Text, "The date has a free slot"),
                        F("next", "Then", "Where it goes next, if not to the following step.", TemplateInput.Text, "Step 5"),
                    ]),
                F("outcomes", "Ends with", "The ways it can end, one per line.", TemplateInput.List, A("Order confirmed", "Slot released")),
                F("errorHandling", "When it goes wrong", "What happens if a step fails or takes too long.", TemplateInput.LongText,
                    "If the payment fails, the slot is kept for 30 minutes so the customer can try again."),
                F("schedule", "Schedule", "When it runs, for a scheduled job or a batch.", TemplateInput.Text, "Every night at 02:00"),
            ],
            ["Every step says who does it.", "Every way it can end is listed.", "Says what happens when a step fails."],
            [
                new("satisfies", "outgoing", "functional requirement, business rule", "What it is there for."),
                new("serves", "outgoing", "persona", "Who it is for."),
                new("triggers", "incoming", "persona, screen, domain event, external system, flow", "What starts it."),
                new("participates_in", "incoming", "persona, component, external system, role", "Who and what takes part."),
                new("reads", "outgoing", "entity, data store", "Data it uses."),
                new("writes", "outgoing", "entity, data store", "Data it changes."),
                new("emits", "outgoing", "domain event", "What others hear about."),
                new("verifies", "incoming", "test case", "The tests that prove it."),
            ],
            ["Kind.", "What starts it.", "Steps."],
            ["Every step has someone or something that does it.", "Failures covered.", "The ways it ends listed.", "The components that take part recorded."],
            """
            {"kind":"user flow","trigger":"A customer presses Order on a cake.","participants":["Customer","Order service","Payment provider"],"steps":[{"by":"Customer","action":"Chooses size, flavour and date","data":"size, flavour, date"},{"by":"Order service","action":"Holds a slot and shows the total","condition":"The date has a free slot"},{"by":"Customer","action":"Pays on the provider's page"},{"by":"Payment provider","action":"Reports the payment as settled","data":"order number, amount"},{"by":"Order service","action":"Confirms the order and sends the confirmation"}],"outcomes":["Order confirmed","Slot released"],"errorHandling":"If the payment fails, the slot is kept for 30 minutes so the customer can try again.","facets":{"priority":"must","value":"high","effort":"L"}}
            """),

        // ---- Experience ----

        new("experience.screen", Version, "Screen", Experience, "SCR",
            "A page, view or terminal screen: what it is for, what it shows, and what a person can do there.",
            "A path across several screens (use a flow), or the exact visual design (link to it).",
            [
                F("purpose", "Purpose", "What a person comes here to do.", TemplateInput.LongText, "Choose a cake's size, flavour and pick-up date, and see the price.", required: true),
                F("platform", "Platform", "Where it runs.", TemplateInput.Choice, "web",
                    choices: ["web", "iOS", "Android", "desktop", "TV", "kiosk", "terminal", "other"]),
                F("keyContent", "Shows", "What must be visible, most important first, one per line.", TemplateInput.List,
                    A("The earliest date available", "The total price"), required: true),
                F("actions", "Actions", "What a person can do, and what happens.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["label"] = "Order", ["result"] = "Holds the slot and opens payment" }), required: true,
                    columns:
                    [
                        F("label", "Action", "What it is called on the screen.", TemplateInput.Text, "Order", required: true),
                        F("result", "Result", "What happens.", TemplateInput.LongText, "Holds the slot and opens payment", required: true),
                    ]),
                F("states", "States", "What it looks like when things are not ideal.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["state"] = "error", ["shows"] = "The slot was just taken; here are the next three dates" }),
                    columns:
                    [
                        F("state", "State", "Which state.", TemplateInput.Choice, "error", required: true,
                            choices: ["empty", "loading", "error", "success", "offline", "no access"]),
                        F("shows", "Shows", "What the person sees then.", TemplateInput.LongText, "The slot was just taken; here are the next three dates", required: true),
                    ]),
                F("navigation", "Navigation", "How a person gets here and where they can go.", TemplateInput.Group,
                    new JsonObject { ["from"] = A("Cake gallery"), ["to"] = A("Payment") },
                    columns:
                    [
                        F("from", "From", "Where a person comes from, one per line.", TemplateInput.List, A("Cake gallery")),
                        F("to", "To", "Where they can go next, one per line.", TemplateInput.List, A("Payment")),
                    ]),
                F("designReference", "Design", "Where the visual design lives.", TemplateInput.Text, "Design file, page Order"),
                F("accessibilityNotes", "Accessibility", "What it needs for keyboard, screen reader, contrast and text size.", TemplateInput.LongText,
                    "The date picker works with the keyboard and announces taken dates."),
            ],
            ["Has one main purpose.", "Every action says what happens.", "Empty, loading and error states are described.", "Accessibility has been thought about."],
            [
                new("satisfies", "outgoing", "functional requirement", "What it is there for."),
                new("serves", "outgoing", "persona", "Who it is for."),
                new("reads", "outgoing", "entity", "What it shows."),
                new("writes", "outgoing", "entity", "What it changes."),
                new("triggers", "outgoing", "flow", "What it starts."),
                new("depends_on", "outgoing", "interface", "Where its data comes from."),
                new("grants", "incoming", "role", "Who may see it."),
            ],
            ["Purpose.", "What it shows."],
            ["Every action has a result.", "Empty, loading and error states described.", "Satisfies a requirement.", "At least one role gives access to it."],
            """
            {"purpose":"Choose a cake's size, flavour and pick-up date, and see the price.","platform":"web","keyContent":["The earliest date available","The total price"],"actions":[{"label":"Order","result":"Holds the slot and opens payment"},{"label":"Back","result":"Returns to the gallery and keeps the choices"}],"states":[{"state":"loading","shows":"The form with dates greyed out"},{"state":"error","shows":"The slot was just taken; here are the next three dates"}],"navigation":{"from":["Cake gallery"],"to":["Payment"]},"accessibilityNotes":"The date picker works with the keyboard and announces taken dates.","facets":{"priority":"must","effort":"M"}}
            """),

        // ---- Architecture and data ----

        new("architecture.external-system", Version, "External system", Architecture, "EXT",
            "A system outside the product that it depends on and someone else runs.",
            "A part you build or deploy yourself (use a component), or the contract you call (use an interface).",
            [
                F("name", "Name", "The system's name.", TemplateInput.Text, "Payment provider", required: true),
                F("purpose", "Used for", "What the product needs it for.", TemplateInput.LongText, "Takes card payments on its own page and reports the result.", required: true),
                F("provider", "Provided by", "Who runs it.", TemplateInput.Text, "An external payment company"),
                F("interfaceSummary", "How it is reached", "The interfaces used, in short.", TemplateInput.LongText, "A hosted payment page, and a signed callback when a payment settles."),
                F("limits", "Limits", "Rates, quotas and sizes it allows.", TemplateInput.LongText, "100 requests a second; callbacks are retried for 24 hours."),
                F("reliabilityExpectations", "Reliability", "How reliable it is, and what the product does when it is down.", TemplateInput.LongText,
                    "99.9% a month. When it is down, orders are kept for 30 minutes and the customer is told."),
                F("costNotes", "Cost", "What it costs, and what drives the cost.", TemplateInput.LongText, "A fixed fee plus a percentage of each payment."),
            ],
            ["Says what the product does when it is unavailable.", "Limits are known, not assumed.", "Cost is known."],
            [
                new("uses", "incoming", "component", "What stops working without it."),
                new("exposes", "outgoing", "interface", "The contracts it offers."),
                new("participates_in", "outgoing", "flow", "Where it takes part."),
                new("flows_to", "outgoing", "component, data store", "Where its data goes."),
                new("holds", "outgoing", "role", "What it may do in the product."),
            ],
            ["Used for.", "Provided by.", "Cost."],
            ["How it is reached.", "Limits.", "What happens when it is down.", "Its interfaces recorded."],
            """
            {"name":"Payment provider","purpose":"Takes card payments on its own page and reports the result.","provider":"An external payment company","interfaceSummary":"A hosted payment page, and a signed callback when a payment settles.","limits":"100 requests a second; callbacks are retried for 24 hours.","reliabilityExpectations":"99.9% a month. When it is down, orders are kept for 30 minutes and the customer is told.","costNotes":"A fixed fee plus a percentage of each payment.","facets":{"priority":"must"}}
            """),

        new("architecture.data-store", Version, "Data store", Architecture, "DS",
            "Where data physically lives and its shape: a database, cache, search index, bucket, queue of record, file or ledger.",
            "What the data means (use an entity), or the part that reads and writes it (use a component).",
            [
                F("kind", "Kind", "What sort of store it is.", TemplateInput.Choice, "relational", required: true,
                    choices: ["relational", "document", "key-value", "search", "object storage", "cache", "time series", "graph", "file", "ledger", "other"]),
                F("technology", "Technology", "The product used, or the specification that fixes it.", TemplateInput.Text, "PostgreSQL"),
                F("schemaOutline", "Shape", "Its tables, collections, buckets or indexes.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["name"] = "orders", ["keys"] = "order_number", ["indexes"] = "pick_up_date" }),
                    columns:
                    [
                        F("name", "Name", "The table, collection, bucket or index.", TemplateInput.Text, "orders", required: true),
                        F("holds", "Holds", "What one row or object is.", TemplateInput.Text, "One order"),
                        F("keys", "Keys", "What identifies a row or object.", TemplateInput.Text, "order_number"),
                        F("indexes", "Indexes", "What else it is looked up by.", TemplateInput.Text, "pick_up_date"),
                    ]),
                F("retention", "Retention", "How long data is kept.", TemplateInput.Text, "Seven years for orders"),
                F("backup", "Backup", "How it is backed up, and how quickly it can be restored.", TemplateInput.LongText, "Every night, kept for 30 days; restored within an hour."),
                F("sizing", "Size", "How much data, and how fast it grows.", TemplateInput.Text, "1 GB, growing 200 MB a year"),
            ],
            ["Its shape follows from the entities it keeps.", "Backup and restore are stated, not assumed.", "Sensitive data in it is known."],
            [
                new("stores", "outgoing", "entity", "The entities it keeps."),
                new("uses", "incoming", "component", "What connects to it."),
                new("flows_to", "outgoing", "data store, component, external system", "Where its data is copied."),
                new("runs_on", "outgoing", "deployment node, environment", "Where it runs."),
                new("governs", "incoming", "decision, constraint, quality requirement, technical specification", "What must be followed when building it."),
            ],
            ["Kind.", "What it keeps."],
            ["Technology set.", "Tables or collections with their keys.", "Backup and retention.", "The entities it stores recorded."],
            """
            {"kind":"relational","technology":"PostgreSQL","schemaOutline":[{"name":"orders","holds":"One order","keys":"order_number","indexes":"pick_up_date"},{"name":"slots","holds":"Baking capacity on one day","keys":"day"}],"retention":"Seven years for orders","backup":"Every night, kept for 30 days; restored within an hour.","sizing":"1 GB, growing 200 MB a year","facets":{"priority":"must"}}
            """),

        new("architecture.node", Version, "Deployment node", Architecture, "NODE",
            "Where components run: a cloud service, cluster, server, serverless platform, device, browser or phone.",
            "The component that runs there (use a component), or a whole stage such as staging (use an environment).",
            [
                F("kind", "Kind", "What sort of place it is.", TemplateInput.Choice, "server", required: true,
                    choices: ["server", "virtual machine", "container cluster", "serverless platform", "managed cloud service", "browser", "phone or tablet", "device", "edge location", "other"]),
                F("provider", "Provider", "Who provides it.", TemplateInput.Text, "A hosting company"),
                F("region", "Where", "The region or site.", TemplateInput.Text, "Frankfurt"),
                F("capacity", "Capacity", "Processors, memory, storage, or how it scales.", TemplateInput.Text, "4 processors, 8 GB memory, 160 GB disk"),
                F("operatingNotes", "Operating notes", "What someone needs to know to keep it running.", TemplateInput.LongText, "Updates are installed on Monday mornings."),
            ],
            ["Says who provides it and where it is.", "Capacity is stated in numbers."],
            [
                new("runs_on", "incoming", "component, data store", "What runs on it."),
                new("contains", "outgoing", "deployment node", "Smaller places inside it."),
            ],
            ["Kind.", "Provider."],
            ["Where it is.", "Capacity.", "What runs on it recorded."],
            """
            {"kind":"server","provider":"A hosting company","region":"Frankfurt","capacity":"4 processors, 8 GB memory, 160 GB disk","operatingNotes":"Updates are installed on Monday mornings."}
            """),

        // ---- Security and access ----

        new("security.role", Version, "Role", Security, "ROLE",
            "What a kind of user or system may do in the product.",
            "Who the people are and what they want (use a persona).",
            [
                F("name", "Name", "The role's name.", TemplateInput.Text, "Baker", required: true),
                F("description", "Description", "What someone in this role is responsible for.", TemplateInput.LongText, "Bakes the day's orders and marks them as ready.", required: true),
                F("permissions", "May do", "What the role allows. Anything not listed is refused.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["resource"] = "Order", ["actions"] = A("see", "mark as ready") }), required: true,
                    columns:
                    [
                        F("resource", "On", "The entity, screen or operation.", TemplateInput.Text, "Order", required: true),
                        F("actions", "Actions", "What may be done with it, one per line.", TemplateInput.List, A("see", "mark as ready"), required: true),
                        F("condition", "Only if", "A limit on which ones, or when.", TemplateInput.Text, "Orders for today and tomorrow"),
                    ]),
                F("assignment", "Given to", "Who gets the role, and who decides.", TemplateInput.LongText, "Kitchen staff; the shop owner assigns it."),
                F("separationOfDuties", "Must not be combined with", "Roles or duties one person may not also hold.", TemplateInput.LongText, "Whoever issues refunds."),
            ],
            ["Allows only what the job needs.", "Says who gives the role.", "Names what must not be combined."],
            [
                new("grants", "outgoing", "screen, interface, entity, flow, data store", "What it gives access to."),
                new("holds", "incoming", "persona, external system", "Who has it."),
                new("participates_in", "outgoing", "flow", "Where it takes part."),
            ],
            ["Description.", "What it may do."],
            ["Every permission names what it applies to and the actions.", "Who gives the role.", "Every screen and interface has at least one role that may use it."],
            """
            {"name":"Baker","description":"Bakes the day's orders and marks them as ready.","permissions":[{"resource":"Order","actions":["see","mark as ready"],"condition":"Orders for today and tomorrow"}],"assignment":"Kitchen staff; the shop owner assigns it.","separationOfDuties":"Whoever issues refunds.","facets":{"priority":"must"}}
            """),

        // ---- Quality and verification ----

        new("verification.test-case", Version, "Test case", Quality, "TC",
            "A planned check that something works, described so anyone can carry it out and get the same answer.",
            "The result of running it: results are recorded as evidence.",
            [
                F("objective", "Checks that", "What the test proves.", TemplateInput.LongText, "An order cannot be placed for a date less than two days away.", required: true),
                F("level", "Level", "What sort of test it is.", TemplateInput.Choice, "end-to-end", required: true,
                    choices: ["unit", "integration", "contract", "end-to-end", "manual", "performance", "security", "accessibility", "usability"]),
                F("preconditions", "Before", "What must be true before it starts, one per line.", TemplateInput.List, A("Today is Monday", "Every day has a free slot")),
                F("steps", "Steps", "What to do, and what should happen.", TemplateInput.Table,
                    new JsonArray(new JsonObject { ["action"] = "Open the order form", ["expected"] = "Wednesday is the first date offered" }), required: true,
                    columns:
                    [
                        F("action", "Do", "What to do.", TemplateInput.LongText, "Open the order form", required: true),
                        F("expected", "Expect", "What should happen.", TemplateInput.LongText, "Wednesday is the first date offered", required: true),
                    ]),
                F("testData", "Test data", "The data it needs.", TemplateInput.LongText, "One cake in the gallery"),
                F("criteriaCovered", "Criteria covered", "The acceptance criteria it checks, one per line.", TemplateInput.List, A("REQ-ORDER AC-2")),
                F("automated", "Automated", "Whether it runs without a person.", TemplateInput.YesNo, true),
            ],
            ["Fails if the behaviour is wrong.", "Every step has an expected result.", "Anyone can repeat it."],
            [
                new("verifies", "outgoing", "functional requirement, quality requirement, constraint, business rule, interface, state machine, flow", "What it checks."),
                new("mitigates", "outgoing", "risk", "A risk it makes smaller."),
            ],
            ["What it checks.", "Level."],
            ["Steps with expected results.", "Test data.", "Verifies something, with the criteria it covers."],
            """
            {"objective":"An order cannot be placed for a date less than two days away.","level":"end-to-end","preconditions":["Today is Monday","Every day has a free slot"],"steps":[{"action":"Open the order form","expected":"Wednesday is the first date offered"},{"action":"Send an order for Tuesday directly to the order service","expected":"It is refused, and the earliest date is named"}],"testData":"One cake in the gallery","criteriaCovered":["REQ-ORDER AC-2"],"automated":true,"facets":{"priority":"must","effort":"S"}}
            """),

        // ---- Delivery and operations ----

        new("delivery.environment", Version, "Environment", Delivery, "ENV",
            "A place the whole product runs for a purpose: development, test, staging, production.",
            "One machine or service (use a deployment node), or the record that a version arrived there (use a deployment).",
            [
                F("name", "Name", "The environment's name.", TemplateInput.Text, "Staging", required: true),
                F("purpose", "Purpose", "What it is for.", TemplateInput.LongText, "The shop owner tries each release here before customers see it.", required: true),
                F("url", "Address", "Where it is reached.", TemplateInput.Text, "https://staging.example.com"),
                F("dataPolicy", "Data", "What data it may hold.", TemplateInput.Choice, "synthetic", choices: ["real", "masked", "synthetic"]),
                F("accessNotes", "Access", "Who may use it and how they get in. Never a password or key.", TemplateInput.LongText, "Staff accounts only; the shop owner invites people."),
            ],
            ["Says what data it may hold.", "Says who may use it.", "Contains no passwords or keys."],
            [
                new("runs_on", "incoming", "component, data store", "What runs there."),
                new("references", "incoming", "deployment", "What has been deployed to it."),
            ],
            ["Purpose.", "Data."],
            ["Address.", "Access.", "What runs there recorded."],
            """
            {"name":"Staging","purpose":"The shop owner tries each release here before customers see it.","url":"https://staging.example.com","dataPolicy":"synthetic","accessNotes":"Staff accounts only; the shop owner invites people."}
            """),
    ];
}
