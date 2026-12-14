import { describe, expect, it } from "vitest";
import { niceNum, pathOf, segmentPath, segments } from "./chartMath";

describe("segments", () => {
  const at = (i: number, v: number) => [i, v];

  it("splits a series into runs at missing values", () => {
    expect(segments([1, 2, null, null, 5, 6, null, 8], at)).toEqual([
      [
        [0, 1],
        [1, 2],
      ],
      [
        [4, 5],
        [5, 6],
      ],
      [[7, 8]],
    ]);
  });

  it("keeps zero as a value: no requests is 0, not a gap", () => {
    expect(segments([0, 0, 0], at)).toHaveLength(1);
  });

  it("has no runs when there is no data at all", () => {
    expect(segments([null, null], at)).toEqual([]);
    expect(segments([], at)).toEqual([]);
  });
});

describe("segmentPath", () => {
  it("draws a lone point as a short tick so it stays visible", () => {
    expect(segmentPath([[10, 20]], true)).toBe("M8.5,20 L11.5,20");
  });

  it("draws longer runs as a path through their points", () => {
    expect(
      segmentPath(
        [
          [0, 0],
          [10, 5],
        ],
        false,
      ),
    ).toBe("M0,0 L10,5");
  });
});

describe("pathOf", () => {
  it("is empty without points and straight with fewer than three", () => {
    expect(pathOf([], true)).toBe("");
    expect(
      pathOf(
        [
          [0, 0],
          [1, 1],
        ],
        true,
      ),
    ).toBe("M0,0 L1,1");
  });

  it("smooths three or more points with cubic curves ending on each point", () => {
    const d = pathOf(
      [
        [0, 0],
        [10, 10],
        [20, 0],
      ],
      true,
    );
    expect(d.startsWith("M0,0 C")).toBe(true);
    expect(d.endsWith(" 20,0")).toBe(true);
    expect(d.match(/C/g)).toHaveLength(2);
  });
});

describe("niceNum", () => {
  it.each([
    [2_500_000, "2.5M"],
    [3_000_000, "3M"],
    [35_000, "35k"],
    [1_500, "1.5k"],
    [120.4, "120"],
    [12.4, "12"],
    [1.55, "1.6"],
    [0.25, "0.25"],
  ])("%d → %s", (value, label) => {
    expect(niceNum(value)).toBe(label);
  });
});
