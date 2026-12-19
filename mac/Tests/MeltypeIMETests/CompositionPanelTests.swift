// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import Cocoa
import XCTest
@testable import MeltypeIME

final class CompositionPanelTests: XCTestCase {
    func testPlacementPrefersBelowUntilPanelWouldCrossVisibleBottom() throws {
        let screen = NSRect(x: 0, y: 120, width: 1000, height: 700)
        let line = NSRect(x: 80, y: 220, width: 1, height: 24)
        let placement = try XCTUnwrap(CompositionPanelPlacement(start: line, end: line, visible: screen))
        // 入力行の下に 100 pt あり、行との間隔を除くと 94 pt まで収まる。
        let (guide, _) = placement.frame(size: NSSize(width: 400, height: 32))
        let (exact, _) = placement.frame(size: NSSize(width: 400, height: 94))
        let (taller, _) = placement.frame(size: NSSize(width: 400, height: 95))
        XCTAssertLessThan(guide.maxY, line.minY)
        XCTAssertEqual(exact.maxY, guide.maxY)
        XCTAssertEqual(exact.minY, screen.minY)
        XCTAssertGreaterThan(taller.minY, line.maxY)
        XCTAssertTrue(screen.contains(taller))
    }

    func testPlacementKeepsCaretEdgeWhenContentHeightChanges() throws {
        let screen = NSRect(x: -1000, y: 120, width: 1000, height: 700)
        for above in [true, false] {
            let line = NSRect(x: -15, y: above ? 130 : 785, width: 1, height: 28)
            let placement = try XCTUnwrap(CompositionPanelPlacement(start: line, end: line, visible: screen))
            let (small, smallAbove) = placement.frame(size: NSSize(width: 90, height: 32))
            let (large, largeAbove) = placement.frame(size: NSSize(width: 300, height: 260))
            XCTAssertEqual(smallAbove, above)
            XCTAssertEqual(largeAbove, above)
            XCTAssertTrue(screen.contains(small))
            XCTAssertTrue(screen.contains(large))
            XCTAssertEqual(above ? small.minY : small.maxY, above ? large.minY : large.maxY)
            XCTAssertEqual(large.maxX, screen.maxX)
        }
    }

    func testPlacementAvoidsAllWrappedLinesAndRejectsMissingCoordinates() throws {
        let screen = NSRect(x: 0, y: 0, width: 500, height: 400)
        let start = NSRect(x: 160, y: 210, width: 1, height: 30)
        let end = NSRect(x: 10, y: 120, width: 0, height: 30)
        let placement = try XCTUnwrap(CompositionPanelPlacement(start: start, end: end, visible: screen))
        let (guide, _) = placement.frame(size: NSSize(width: 320, height: 32))
        XCTAssertEqual(guide.minX, start.minX)
        XCTAssertLessThan(guide.maxY, end.minY)
        XCTAssertTrue(screen.contains(guide))
        let (frame, _) = placement.frame(size: NSSize(width: 150, height: placement.availableHeight))
        XCTAssertEqual(frame.minX, start.minX)
        XCTAssertGreaterThanOrEqual(frame.minY, start.maxY)
        XCTAssertTrue(screen.contains(frame))
        XCTAssertNil(CompositionPanelPlacement(start: start, end: .zero, visible: screen))
    }

    func testPlacementWithoutCaretStaysOnScreenBottom() {
        let screen = NSRect(x: -1000, y: 120, width: 1000, height: 700)
        let placement = CompositionPanelPlacement(bottomOf: screen)
        let (frame, above) = placement.frame(size: NSSize(width: 300, height: placement.availableHeight))
        XCTAssertTrue(above)
        XCTAssertEqual(frame.midX, screen.midX)
        XCTAssertTrue(screen.contains(frame))
    }

    func testColorSwatchDecodeDecodesCoreRgbaHexOnly() {
        XCTAssertEqual(ColorSwatchRgba.decode("#3b82f6ff"), ColorSwatchRgba(r: 59, g: 130, b: 246, a: 255))
        XCTAssertEqual(ColorSwatchRgba.decode("#ff000080"), ColorSwatchRgba(r: 255, g: 0, b: 0, a: 128))
        XCTAssertNil(ColorSwatchRgba.decode(nil))
        XCTAssertNil(ColorSwatchRgba.decode("#3b82f6"))
        XCTAssertNil(ColorSwatchRgba.decode("rgb(59, 130, 246)"))
    }
}
