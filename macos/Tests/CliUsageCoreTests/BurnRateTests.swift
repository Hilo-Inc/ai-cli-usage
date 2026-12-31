import XCTest
@testable import CliUsageCore

final class BurnRateTrackerTests: XCTestCase {
    private let t = Date(timeIntervalSince1970: 1_800_000_000)
    private func min(_ minutes: Double) -> Date { t.addingTimeInterval(minutes * 60) }

    private func group(_ used: Double, _ reset: Date?, name: String? = nil, known: Bool = true) -> QuotaGroup {
        QuotaGroup(groupName: name,
                   fiveHour: QuotaWindow(label: "5h Session", remainingPercent: 100 - used, resetsAt: reset, isKnown: known))
    }

    private func report(_ at: Date, _ groups: QuotaGroup...) -> CliUsageReport {
        CliUsageReport(cliId: "claude", displayName: "Claude Code", accentHex: "#FFFFFF",
                       isInstalled: true, isSuccess: true, updatedAt: at, groups: groups)
    }

    private func report(_ at: Date, _ used: Double, _ reset: Date?) -> CliUsageReport { report(at, group(used, reset)) }

    /// Records every report, then evaluates the last one's only pool.
    private func evaluate(_ now: Date, _ reports: CliUsageReport...) -> BurnReading {
        let tracker = BurnRateTracker()
        reports.forEach(tracker.record)
        return tracker.evaluate(cliId: "claude", group: reports.last!.groups[0], now: now)
    }

    private func assertRunsOut(inMinutes minutes: Double, _ reading: BurnReading, line: UInt = #line) {
        XCTAssertEqual(reading.level, .willRunOut, line: line)
        XCTAssertEqual((reading.timeToEmpty ?? -1) / 60, minutes, accuracy: 0.001, line: line)
    }

    func testRecentReadingsCalm() {
        XCTAssertEqual(evaluate(min(20), report(t, 10, min(180)), report(min(20), 12, min(180))).level, .calm)
    }

    func testRecentReadingsClose() {
        XCTAssertEqual(evaluate(min(20), report(t, 40, min(170)), report(min(20), 46, min(170))).level, .close)
    }

    func testRecentReadingsWillRunOut() {
        assertRunsOut(inMinutes: 40, evaluate(min(20), report(t, 40, min(180)), report(min(20), 60, min(180))))
    }

    func testIdleShowsNothing() {
        XCTAssertEqual(evaluate(min(20), report(t, 40, min(180)), report(min(20), 40, min(180))).level, .none)
    }

    func testAlmostIdleIsCalm() {
        XCTAssertEqual(evaluate(min(20), report(t, 40, min(180)), report(min(20), 40 + 1e-9, min(180))).level, .calm)
    }

    func testOneReadingUsesSessionAverage() {
        assertRunsOut(inMinutes: 60, evaluate(t, report(t, 50, min(240))))
    }

    func testSessionUnderTenMinutesIsNone() {
        XCTAssertEqual(evaluate(t, report(t, 5, min(295))).level, .none)
    }

    func testCachedReadingIgnored() {
        assertRunsOut(inMinutes: 40, evaluate(min(30),
            report(t, 40, min(180)), report(min(20), 60, min(180)), report(min(20), 60, min(180))))
    }

    func testUsageDropClearsHistory() {
        XCTAssertEqual(evaluate(min(20), report(t, 90, min(20)), report(min(20), 2, min(320))).level, .none)
    }

    func testResetJitterKeepsHistory() {
        assertRunsOut(inMinutes: 40, evaluate(min(20),
            report(t, 40, min(180)), report(min(20), 60, min(180).addingTimeInterval(5))))
    }

    func testResetPassedIsNone() {
        XCTAssertEqual(evaluate(min(30), report(t, 40, min(25)), report(min(20), 60, min(25))).level, .none)
    }

    func testNoResetIsNone() {
        XCTAssertEqual(evaluate(t, report(t, 0, nil)).level, .none)
    }

    func testEmptyIsNone() {
        XCTAssertEqual(evaluate(min(20), report(t, 90, min(180)), report(min(20), 100, min(180))).level, .none)
    }

    func testUnknownWindowIsNone() {
        XCTAssertEqual(evaluate(t, report(t, group(50, min(180), known: false))).level, .none)
    }

    func testPoolsAreTrackedSeparately() {
        let tracker = BurnRateTracker()
        tracker.record(report(t, group(10, min(180), name: "Gemini"), group(40, min(180), name: "Claude & GPT")))
        let latest = report(min(20), group(10, min(180), name: "Gemini"), group(60, min(180), name: "Claude & GPT"))
        tracker.record(latest)

        XCTAssertEqual(tracker.evaluate(cliId: "claude", group: latest.groups[0], now: min(20)).level, .none)
        assertRunsOut(inMinutes: 40, tracker.evaluate(cliId: "claude", group: latest.groups[1], now: min(20)))
    }
}

final class PanelGaugeTests: XCTestCase {
    private let now = Date(timeIntervalSince1970: 1_800_000_000)
    private var reset: Date { now.addingTimeInterval(3 * 3600) }

    private func left(_ percent: Double) -> QuotaWindow {
        QuotaWindow(label: "w", remainingPercent: percent, resetsAt: reset, isKnown: true)
    }

    private func pool(_ session: Double?, _ weekly: Double? = 90, name: String? = nil) -> QuotaGroup {
        QuotaGroup(groupName: name,
                   fiveHour: session.map(left) ?? .unknown("5h Session"),
                   weekly: weekly.map(left) ?? .unknown("Weekly"))
    }

    private func report(_ at: Date, _ pools: [QuotaGroup]) -> CliUsageReport {
        CliUsageReport(cliId: "agy", displayName: "Antigravity", accentHex: "#5B9BFF",
                       isInstalled: true, isSuccess: true, updatedAt: at, groups: pools)
    }

    private func gauge(_ pools: QuotaGroup..., showUsed: Bool = false) -> PanelGauge {
        .from(report(now, pools), tracker: BurnRateTracker(), refreshStartedAt: now, now: now, showUsed: showUsed)
    }

    private func sample(_ id: String, _ left: Double?, burn: BurnReading = BurnReading(), weekly: Double? = nil) -> PanelGauge {
        PanelGauge(cliId: id, shortName: id, accentHex: "#FFFFFF", sessionLeft: left, burn: burn, weeklyLeft: weekly)
    }

    func testPicksPoolWithLeastSessionLeft() {
        XCTAssertEqual(gauge(pool(80), pool(18)).sessionLeft, 18)
    }

    func testPicksPoolThatRunsOutBeforeItsReset() {
        // Lowest, but resets in 10 minutes. The others are 2 hours in: 60% used lasts 80 more minutes, 65% about 65.
        let resetsSoon = QuotaGroup(
            fiveHour: QuotaWindow(label: "w", remainingPercent: 30, resetsAt: now.addingTimeInterval(600), isKnown: true),
            weekly: left(90))
        let result = gauge(resetsSoon, pool(40), pool(35))
        XCTAssertEqual(result.sessionLeft, 35)
        XCTAssertEqual(result.burn.level, .willRunOut)
    }

    func testUnknownPools() {
        XCTAssertEqual(gauge(pool(nil), pool(80)).sessionLeft, 80)
        XCTAssertNil(gauge(pool(nil)).sessionLeft)
        XCTAssertNil(gauge(pool(nil), showUsed: true).sessionShown)
    }

    func testShortNameMatchesCompactStrip() {
        XCTAssertEqual(gauge(pool(80)).shortName, "agy")
    }

    func testCustomLabelReplacesNameAndTooltipTitle() {
        let result = PanelGauge.from(report(now, [pool(80)]), tracker: BurnRateTracker(),
                                     refreshStartedAt: now, now: now, label: "Home")
        XCTAssertEqual(result.shortName, "Home")
        XCTAssertTrue(result.tooltip.hasPrefix("Home\n"))
    }

    func testFailedReportIsNilWithError() {
        let failed = CliUsageReport(cliId: "claude", displayName: "Claude Code", accentHex: "#E08256",
                                    isInstalled: true, errorMessage: "Token expired")
        let result = PanelGauge.from(failed, tracker: BurnRateTracker(), refreshStartedAt: now, now: now)
        XCTAssertNil(result.sessionLeft)
        XCTAssertTrue(result.tooltip.contains("Token expired"))
    }

    func testWeeklyLeftIsLowestKnownWeek() {
        XCTAssertEqual(gauge(pool(80, 90)).weeklyLeft, 90)
        XCTAssertNil(gauge(pool(80, nil)).weeklyLeft)
        XCTAssertEqual(gauge(pool(20, 60), pool(80, 8)).weeklyLeft, 8)
    }

    func testStaleWhenOlderThanRefresh() {
        let tracker = BurnRateTracker()
        XCTAssertTrue(PanelGauge.from(report(now.addingTimeInterval(-180), [pool(80)]), tracker: tracker,
                                      refreshStartedAt: now, now: now).isStale)
        XCTAssertFalse(PanelGauge.from(report(now.addingTimeInterval(1), [pool(80)]), tracker: tracker,
                                       refreshStartedAt: now, now: now).isStale)
    }

    func testSpeedTextFormats() {
        func text(_ level: BurnLevel, _ minutes: Double?) -> String {
            sample("x", 50, burn: BurnReading(level: level, timeToEmpty: minutes.map { $0 * 60 })).speedText
        }
        XCTAssertEqual(text(.none, nil), "")
        XCTAssertEqual(text(.calm, 600), "›")
        XCTAssertEqual(text(.close, 200), "››")
        XCTAssertEqual(text(.willRunOut, 40), "››› 40m")
        XCTAssertEqual(text(.willRunOut, 65), "››› 1h 5m")
        XCTAssertEqual(text(.willRunOut, 59.8), "››› 1h")
    }

    func testTooltipListsEveryPool() {
        // 80% used 2 hours into the session: 40% an hour, so the last 20% goes in 30 minutes.
        let result = gauge(pool(95, 70, name: "Gemini"), pool(20, 60, name: "Claude & GPT"))
        for expected in ["Gemini", "95%", "70%", "Claude & GPT", "20%", "60%",
                         left(20).resetLocalTime(now: now), "Runs out in about 30m at this pace"] {
            XCTAssertTrue(result.tooltip.contains(expected), "missing \(expected)")
        }
    }

    func testShowUsedSwitchesEveryPercentage() {
        let used = gauge(pool(20, 8), showUsed: true)
        XCTAssertEqual(used.sessionShown, 80)
        XCTAssertEqual(used.weeklyShown, 92)
        XCTAssertTrue(used.tooltip.contains("Session: 80% used"))
        XCTAssertTrue(used.tooltip.contains("Weekly: 92% used"))
        // Colors and urgency still go by what is left.
        XCTAssertEqual(used.sessionLeft, 20)
        XCTAssertEqual(used.speedText, "››› 30m")

        let remaining = gauge(pool(20, 8))
        XCTAssertEqual(remaining.sessionShown, 20)
        XCTAssertEqual(remaining.weeklyShown, 8)
        XCTAssertTrue(remaining.tooltip.contains("Session: 20% left"))
    }

    func testMostUrgentPrefersRunningOutSoonest() {
        let low = sample("low", 5)
        let soon = sample("soon", 40, burn: BurnReading(level: .willRunOut, timeToEmpty: 30 * 60))
        let later = sample("later", 30, burn: BurnReading(level: .willRunOut, timeToEmpty: 60 * 60))
        XCTAssertEqual(PanelGauge.mostUrgent([low, later, soon])?.cliId, "soon")
    }

    func testMostUrgentFallsBackToLowestLimit() {
        let healthy = sample("healthy", 50)
        let weekly = sample("weekly", 90, weekly: 4)
        let unknown = sample("unknown", nil)
        XCTAssertEqual(PanelGauge.mostUrgent([unknown, healthy, weekly])?.cliId, "weekly")
        XCTAssertNil(PanelGauge.mostUrgent([]))
    }

    func testMostUrgentIgnoresWeekThatIsNotLow() {
        let session = sample("session", 50, weekly: 90)
        let weekly = sample("weekly", 90, weekly: 30)
        XCTAssertEqual(PanelGauge.mostUrgent([weekly, session])?.cliId, "session")
    }

    func testOldSettingsFileKeepsLayout() throws {
        let settings = try JSONDecoder().decode(WidgetSettings.self, from: Data(#"{ "IsCollapsed": true }"#.utf8))
        XCTAssertTrue(settings.isCollapsed)
        XCTAssertFalse(settings.showTaskbarPanel)
        XCTAssertTrue(settings.isVisible("claude"))
        XCTAssertNil(settings.label(for: "claude"))
    }

    func testLabelsAndVisibilitySurviveSaving() throws {
        var settings = WidgetSettings()
        settings.setLabel(" Work ", for: "claude")
        settings.setVisible(false, for: "codex")

        let data = try JSONEncoder().encode(settings)
        let raw = String(decoding: data, as: UTF8.self)
        XCTAssertTrue(raw.contains(#""CliLabels":{"claude":"Work"}"#), raw)
        XCTAssertTrue(raw.contains(#""HiddenClis":["codex"]"#), raw)

        let loaded = try JSONDecoder().decode(WidgetSettings.self, from: data)
        XCTAssertEqual(loaded.label(for: "claude"), "Work")
        XCTAssertFalse(loaded.isVisible("codex"))
        XCTAssertTrue(loaded.isVisible("claude"))
    }

    func testNullLabelsAndVisibilityMeanDefaults() throws {
        let settings = try JSONDecoder().decode(
            WidgetSettings.self, from: Data(#"{ "CliLabels": null, "HiddenClis": null }"#.utf8))
        XCTAssertNil(settings.label(for: "claude"))
        XCTAssertTrue(settings.isVisible("claude"))
    }

    func testBlankLabelRestoresDefault() {
        var settings = WidgetSettings()
        settings.setLabel("Work", for: "claude")
        settings.setLabel("  ", for: "claude")
        XCTAssertNil(settings.label(for: "claude"))
    }

    func testHiddenTwiceShowsAgainAtOnce() {
        var settings = WidgetSettings()
        settings.setVisible(false, for: "codex")
        settings.setVisible(false, for: "codex")
        settings.setVisible(true, for: "codex")
        XCTAssertTrue(settings.isVisible("codex"))
    }
}
