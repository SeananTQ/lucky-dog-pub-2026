"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const fs = require("node:fs");
const path = require("node:path");
const { buildArtifacts: build, buildChannelArtifact } = require("./build-steam-item-defs");
const slots = JSON.parse(fs.readFileSync(path.join(__dirname, "../../lucky-dog-rise/Data/Json/tbequipmentslotconfig.json"), "utf8"));
function buildArtifacts(...args) {
    while (args.length < 9) args.push([]);
    return build(...args, slots);
}

function definition(Id, overrides = {}) {
    return {
        Id, Key: `Test_${Id}`, Type: 1, Name: `Test ${Id}`, Description: "",
        PromoRule: "", GrantedManually: false, Tradable: false, Marketable: false,
        GameOnly: true, StoreHidden: true, AutoStack: false, Bundle: "", IsEnabled: true,
        Tags: "", Exchange: "", ...overrides,
    };
}

function outfit(overrides = {}) {
    return {
        Id: 1002, Name: "Test outfit", ItemType: 1, ItemRarity: 4, AcquisitionType: 2,
        SteamItemDefId: 101002, SteamItemDefType: 1, SteamDescription: "",
        SteamGameOnly: true, SteamTradable: false, SteamMarketable: false,
        SteamAutoStack: false, SteamHidden: false, SteamDisplayType: "",
        SteamTags: "recycle:rare", SteamIconUrl: "", SteamIconUrlLarge: "", ...overrides,
    };
}

function experiment(exchange = "recycle_test:rare*10") {
    return [
        definition(411001, { Tags: "rarity:rare;recycle_test:rare" }),
        definition(411011, { Tags: "rarity:epic" }),
        definition(411012, { Tags: "rarity:epic" }),
        definition(411101, { Type: 3, Bundle: "411011x1;411012x1", Exchange: exchange }),
    ];
}

test("tag and explicit-ID recipes retain Steam syntax and random output weights", () => {
    for (const exchange of ["recycle_test:rare*10", "411001x10", "411001x10;recycle_test:rare*10", "411001x5,recycle_test:rare*5"]) {
        const result = buildArtifacts(experiment(exchange), []);
        assert.deepEqual(result.errors, []);
        assert.equal(result.items.find(x => x.itemdefid === 411101).exchange, exchange);
        assert.equal(result.items.find(x => x.itemdefid === 411101).bundle, "411011x1;411012x1");
        assert.equal(result.items.find(x => x.itemdefid === 411001).tags, "rarity:rare;recycle_test:rare");
    }
});

test("malformed or nonpositive exchange quantities fail before schema generation", () => {
    for (const exchange of ["", "recycle_test:rarex10", "recycle_test:rare*0", "411001x0", "411001*10", "411001x4294967296", "recycle_test:rare*10;", "recycle_test:rare*10,", "rarity:rare&type:outfit*10"]) {
        // Blank means no recipe, so test a deliberately empty material in that case.
        const result = buildArtifacts(experiment(exchange || ";"), []);
        assert.ok(result.errors.some(e => e.includes("Exchange")), `${exchange}: ${result.errors}`);
    }
});

test("explicit exchange materials must exist and be concrete inventory items", () => {
    for (const exchange of ["411099x10", "411101x10"]) {
        const result = buildArtifacts(experiment(exchange), []);
        assert.ok(result.errors.some(e => e.includes("Exchange")));
    }
    const disabled = experiment("411001x10");
    disabled[0].IsEnabled = false;
    assert.ok(buildArtifacts(disabled, []).errors.some(e => e.includes("411001") && e.includes("未导出")));
});

test("recycling eligibility rejects drinks, initial, retired, debug, special and top rarity", () => {
    for (const overrides of [
        { ItemType: 9 }, { ItemType: 14 }, { AcquisitionType: 1 },
        { AcquisitionType: 3 }, { AcquisitionType: 5 }, { AcquisitionType: 6 },
        { ItemRarity: 1, SteamTags: "recycle:mythic" },
        { ItemRarity: 21, SteamTags: "recycle:special_1" },
        { ItemRarity: 22, SteamTags: "recycle:special_2" },
    ]) {
        assert.ok(buildArtifacts([], [], [outfit(overrides)]).errors.some(e => e.includes("recycle")), JSON.stringify(overrides));
    }
    assert.deepEqual(buildArtifacts([], [], [outfit({ ItemType: 13 })]).errors, []);
    assert.deepEqual(buildArtifacts([], [], [outfit({ AcquisitionType: 4 })]).errors, []);
});

test("recycling tags track the real rarity, preserve other tags and can be omitted", () => {
    for (const SteamTags of ["recycle:epic", "recycle:rare;recycle:epic", "recycle:rare;recycle:rare", "Recycle:rare", "rarity:rare"]) {
        assert.ok(buildArtifacts([], [], [outfit({ SteamTags })]).errors.length > 0, SteamTags);
    }
    const result = buildArtifacts([], [], [outfit({ SteamTags: "color:red;recycle:rare" })]);
    assert.deepEqual(result.errors, []);
    assert.equal(result.items[0].tags, "rarity:rare;color:red;recycle:rare");
    assert.deepEqual(buildArtifacts([], [], [outfit({ ItemType: 9, SteamTags: "" })]).errors, []);
});

test("Playtest-only experiment definitions disappear from Release; ID references cannot leak", () => {
    const ranges = JSON.parse(fs.readFileSync(path.join(__dirname, "../../lucky-dog-rise/Data/Json/tbsteamitemdefidrange.json"), "utf8"));
    const build = definitions => buildArtifacts(definitions, [], [], [], [], [], [], ranges);
    const result = build(experiment());
    assert.deepEqual(result.errors, []);
    assert.equal(buildChannelArtifact(result, "playtest").items.length, 4);
    const release = buildChannelArtifact(result, "release");
    assert.deepEqual(release.errors, []);
    assert.deepEqual(release.items, []);
    const leaking = build([...experiment(), definition(301999, {
        Type: 3, Bundle: "101002x1", Exchange: "411001x10",
    })]);
    assert.ok(buildChannelArtifact(leaking, "release").errors.some(e => e.includes("Exchange") && e.includes("411001")));
});

test("old exports without Exchange and Tags remain supported", () => {
    const records = experiment();
    for (const row of records) { delete row.Exchange; delete row.Tags; }
    const result = buildArtifacts(records, []);
    assert.deepEqual(result.errors, []);
    assert.ok(result.items.every(item => !("exchange" in item) && !("tags" in item)));
});
