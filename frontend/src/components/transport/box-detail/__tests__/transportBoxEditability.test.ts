import { isFormEditable } from "../transportBoxEditability";

describe("isFormEditable", () => {
  it.each([
    // [state, fieldType, expected]
    ["New", "boxNumber", true],
    ["New", "items", false],
    ["New", "notes", true],
    ["Opened", "boxNumber", false],
    ["Opened", "items", true],
    ["Opened", "notes", true],
    ["InTransit", "boxNumber", false],
    ["InTransit", "items", false],
    ["InTransit", "notes", true],
  ] as const)("state=%s field=%s -> %s", (state, fieldType, expected) => {
    expect(isFormEditable(state, fieldType)).toBe(expected);
  });

  it.each(["Received", "InSwap", "Stocked", "Closed", "Error", "Reserve", "Quarantine"])(
    "only allows notes when state is %s",
    (state) => {
      expect(isFormEditable(state, "notes")).toBe(true);
      expect(isFormEditable(state, "items")).toBe(false);
      expect(isFormEditable(state, "boxNumber")).toBe(false);
    },
  );

  it("only allows notes when state is undefined (box not loaded yet)", () => {
    expect(isFormEditable(undefined, "notes")).toBe(true);
    expect(isFormEditable(undefined, "items")).toBe(false);
    expect(isFormEditable(undefined, "boxNumber")).toBe(false);
  });
});
