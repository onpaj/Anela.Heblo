import { readSalesMultiplierCookie } from "../ManufacturingStockAnalysis";

// Isolated unit tests for the module-level cookie reader. The function is pure
// apart from reading document.cookie, so no component rendering is needed.
describe("readSalesMultiplierCookie", () => {
  const COOKIE = "manufacturing-stock-sales-multiplier";
  const OTHER_COOKIES = ["a", "b", `x-${COOKIE}`];

  const setCookieRaw = (value: string) => {
    document.cookie = `${COOKIE}=${value}; path=/; max-age=31536000`;
  };

  const clearAll = () => {
    [COOKIE, ...OTHER_COOKIES].forEach((name) => {
      document.cookie = `${name}=; max-age=0; path=/`;
    });
  };

  beforeEach(() => clearAll());
  afterEach(() => clearAll());

  it("returns the 1.0 default when the cookie is absent", () => {
    expect(readSalesMultiplierCookie()).toBe(1.0);
  });

  it("returns the parsed value for an in-range cookie", () => {
    setCookieRaw("1.5");
    expect(readSalesMultiplierCookie()).toBe(1.5);
  });

  it.each([
    ["0.1", 0.1],
    ["3.0", 3.0],
    ["3", 3],
  ])("accepts the exact boundary value %s", (raw, expected) => {
    setCookieRaw(raw);
    expect(readSalesMultiplierCookie()).toBe(expected);
  });

  it.each(["0.05", "0.09", "0", "-1"])(
    "returns the default (does not clamp) for below-minimum value %s",
    (raw) => {
      setCookieRaw(raw);
      expect(readSalesMultiplierCookie()).toBe(1.0);
    },
  );

  it.each(["5.0", "3.01", "100"])(
    "returns the default (does not clamp) for above-maximum value %s",
    (raw) => {
      setCookieRaw(raw);
      expect(readSalesMultiplierCookie()).toBe(1.0);
    },
  );

  it.each(["abc", "NaN", ""])(
    "returns the default without throwing for non-numeric value '%s'",
    (raw) => {
      setCookieRaw(raw);
      expect(() => readSalesMultiplierCookie()).not.toThrow();
      expect(readSalesMultiplierCookie()).toBe(1.0);
    },
  );

  // Documents current parseFloat behaviour: a numeric prefix is accepted and
  // trailing garbage is ignored rather than rejected.
  it("accepts a numeric prefix followed by non-numeric characters", () => {
    setCookieRaw("1.5abc");
    expect(readSalesMultiplierCookie()).toBe(1.5);
  });

  it("finds the cookie among other cookies", () => {
    document.cookie = "a=1; path=/";
    setCookieRaw("2.5");
    document.cookie = "b=2; path=/";
    expect(readSalesMultiplierCookie()).toBe(2.5);
  });

  it("ignores a cookie whose name merely ends with the target name", () => {
    document.cookie = `x-${COOKIE}=2.5; path=/`;
    expect(readSalesMultiplierCookie()).toBe(1.0);
  });
});
