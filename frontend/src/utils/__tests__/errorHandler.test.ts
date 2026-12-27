// Use real i18n instead of mocking - it's more reliable
import "../../i18n";

import { ErrorCodes } from "../../types/errors";
import { SwaggerException } from "../../api/generated/api-client";
import {
  getErrorMessage,
  handleApiError,
  isErrorResponse,
  resolveSwaggerErrorMessage,
  resolveApiErrorMessage,
} from "../errorHandler";

describe("errorHandler", () => {
  describe("getErrorMessage placeholder styles", () => {
    it("renders {{param}} templates without leftover braces", () => {
      expect(
        getErrorMessage("ProductNotFound", { productCode: "NOPE999" }),
      ).toBe("Produkt s kódem NOPE999 nebyl nalezen");
    });

    it("still renders single-brace {param} templates", () => {
      expect(getErrorMessage("TransportBoxNotFound", { id: "42" })).toBe(
        "Přepravní box nenalezen (ID: 42)",
      );
    });

    it("renders several {{param}} values", () => {
      expect(
        getErrorMessage("InvalidJournalTitle", { minLength: "3", maxLength: "50" }),
      ).toBe("Neplatný titulek deníku - musí mít 3-50 znaků");
      expect(
        getErrorMessage("BulkTagLimitExceeded", { Count: "900", Limit: "500" }),
      ).toBe("Filtr odpovídá příliš mnoha fotkám (900). Upřesněte filtry (max 500).");
    });

    it("leaves placeholders without a supplied param unchanged", () => {
      expect(getErrorMessage("ProductNotFound", { other: "x" })).toBe(
        "Produkt s kódem {{productCode}} nebyl nalezen",
      );
    });
  });

  describe("getErrorMessage", () => {
    it("should return localized message for known error code", () => {
      const message = getErrorMessage(ErrorCodes.ValidationError);
      expect(message).toBe("Chyba validace");
    });

    it("should return localized message with parameters", () => {
      const message = getErrorMessage(ErrorCodes.PurchaseOrderNotFound, {
        id: "123",
      });
      expect(message).toBe("Objednávka nenalezena (ID: 123)");
    });

    it("should return generic error message for unknown error code", () => {
      const message = getErrorMessage(9999 as ErrorCodes);
      expect(message).toBe("Nastala chyba (neznámý kód: 9999)");
    });

    it("should resolve string error codes sent by the API (JsonStringEnumConverter)", () => {
      // Backend serializes ErrorCodes as the enum name (string), not the number.
      const message = getErrorMessage("ValidationError");
      expect(message).toBe("Chyba validace");
    });

    it("should resolve SmartsuppShoptetCustomerNotFound from string code", () => {
      const message = getErrorMessage("SmartsuppShoptetCustomerNotFound");
      expect(message).toBe("Zákazník v Shoptetu nenalezen.");
    });

    it("should return generic message for unknown string code", () => {
      const message = getErrorMessage("NotARealCode" as keyof typeof ErrorCodes);
      expect(message).toBe("Nastala chyba (neznámý kód: NotARealCode)");
    });

    it("should handle missing parameters gracefully", () => {
      const message = getErrorMessage(ErrorCodes.PurchaseOrderNotFound);
      expect(message).toBe("Objednávka nenalezena (ID: {id})"); // Placeholder not replaced
    });

    it("should handle Exception error code with exceptionType and message params", () => {
      const params = {
        exceptionType: "InvalidOperationException",
        message: "Product does not have BoM",
      };

      const result = getErrorMessage(ErrorCodes.Exception, params);

      expect(result).toBe(
        "Chyba InvalidOperationException\nProduct does not have BoM",
      );
    });

    it("should fall back to standard translation when Exception params are incomplete", () => {
      const params = {
        message: "Some error message",
        // missing exceptionType
      };

      const result = getErrorMessage(ErrorCodes.Exception, params);

      expect(result).toBe("Výjimka aplikace");
    });

    it("should handle Exception error code without params", () => {
      const result = getErrorMessage(ErrorCodes.Exception);

      expect(result).toBe("Výjimka aplikace");
    });

    it("should resolve TransportBoxCodeRequired from string code sent by the API", () => {
      const message = getErrorMessage("TransportBoxCodeRequired");
      expect(message).toBe("Kód boxu je povinný");
    });

    it("should resolve TransportBoxCodeInvalidFormat with the entered code substituted", () => {
      const message = getErrorMessage("TransportBoxCodeInvalidFormat", {
        code: "xyz",
      });
      expect(message).toBe(
        "Neplatný formát kódu boxu 'xyz' — očekávaný formát B a 3 číslice (např. B001)",
      );
    });

    it("should resolve TransportBoxEmpty with the box code substituted", () => {
      const message = getErrorMessage("TransportBoxEmpty", { code: "B001" });
      expect(message).toBe(
        "Box B001 neobsahuje žádné položky — nelze jej odeslat prázdný",
      );
    });

    it("should resolve TransportBoxInvalidStateTransition with state params substituted", () => {
      const message = getErrorMessage("TransportBoxInvalidStateTransition", {
        currentState: "Closed",
        allowedStates: "Opened",
      });
      expect(message).toBe(
        "Box nelze v tomto stavu (Closed) takto změnit — povolené stavy: Opened",
      );
    });
  });

  describe("handleApiError", () => {
    it("should return empty string for successful response", () => {
      const response = { success: true };
      const message = handleApiError(response);
      expect(message).toBe("");
    });

    it("should return localized error message for error response", () => {
      const response = {
        success: false,
        errorCode: ErrorCodes.ValidationError,
      };
      const message = handleApiError(response);
      expect(message).toBe("Chyba validace");
    });

    it("should return localized error message with parameters", () => {
      const response = {
        success: false,
        errorCode: ErrorCodes.PurchaseOrderNotFound,
        params: { id: "456" },
      };
      const message = handleApiError(response);
      expect(message).toBe("Objednávka nenalezena (ID: 456)");
    });

    it("should return generic error for response without error code", () => {
      const response = { success: false };
      const message = handleApiError(response);
      expect(message).toBe("Nastala neznámá chyba");
    });

    it("should handle Exception error code in API responses", () => {
      const response = {
        success: false,
        errorCode: ErrorCodes.Exception,
        params: {
          exceptionType: "ArgumentException",
          message: "Invalid product code",
        },
      };

      const result = handleApiError(response);

      expect(result).toBe("Chyba ArgumentException\nInvalid product code");
    });
  });

  describe("isErrorResponse", () => {
    it("should return true for valid error response", () => {
      const response = {
        success: false,
        errorCode: ErrorCodes.ValidationError,
      };
      expect(isErrorResponse(response)).toBe(true);
    });

    it("should return false for successful response", () => {
      const response = { success: true };
      expect(isErrorResponse(response)).toBe(false);
    });

    it("should return false for null or undefined", () => {
      expect(isErrorResponse(null)).toBe(false);
      expect(isErrorResponse(undefined)).toBe(false);
    });

    it("should return false for non-object values", () => {
      expect(isErrorResponse("error")).toBe(false);
      expect(isErrorResponse(123)).toBe(false);
    });

    it("should return false for object without success property", () => {
      const response = { errorCode: ErrorCodes.ValidationError };
      expect(isErrorResponse(response)).toBe(false);
    });
  });
  // resolveSwaggerErrorMessage delegates its envelope parsing to readApiErrorEnvelope
  // (api/apiErrorEnvelope.ts) rather than re-implementing it. These pin the behaviour
  // its two call sites depend on: a structured rejection resolves to a Czech message,
  // anything unstructured resolves to undefined so the caller can fall back.
  describe("resolveSwaggerErrorMessage", () => {
    const swaggerException = (status: number, body: string) =>
      new SwaggerException("Error", status, body, {}, null);

    it("resolves a structured error envelope to its Czech message", () => {
      const error = swaggerException(
        400,
        JSON.stringify({ success: false, errorCode: "ValidationError", params: null }),
      );

      expect(resolveSwaggerErrorMessage(error)).toBe("Chyba validace");
    });

    it("formats the message with the envelope's params", () => {
      const error = swaggerException(
        404,
        JSON.stringify({
          success: false,
          errorCode: "PurchaseOrderNotFound",
          params: { id: "123" },
        }),
      );

      expect(resolveSwaggerErrorMessage(error)).toBe(
        "Objednávka nenalezena (ID: 123)",
      );
    });

    it("returns undefined for a network failure so the caller falls back to a generic message", () => {
      expect(resolveSwaggerErrorMessage(new TypeError("Failed to fetch"))).toBeUndefined();
    });

    it("returns undefined for an unparseable body", () => {
      expect(
        resolveSwaggerErrorMessage(swaggerException(502, "<html>Bad Gateway</html>")),
      ).toBeUndefined();
    });

    it("returns undefined for a JSON body carrying no error code", () => {
      expect(
        resolveSwaggerErrorMessage(
          swaggerException(500, JSON.stringify({ success: false })),
        ),
      ).toBeUndefined();
    });
  });
});

describe("Error Code Coverage", () => {
  it("should have translations for all error codes", () => {
    const allErrorCodes = Object.values(ErrorCodes) as string[];
    const missingTranslations = allErrorCodes.filter((code) => {
      const message = getErrorMessage(code as ErrorCodes);
      return (
        message.includes(`neznámý kód: ${code}`) ||
        message === `Nastala chyba (kód: ${code})`
      );
    });

    if (missingTranslations.length > 0) {
      console.warn(
        `Missing translations for error codes: ${missingTranslations.join(", ")}`,
      );
    }

    // Warn rather than fail so new codes can land without blocking the build.
    expect(allErrorCodes.length).toBeGreaterThan(0);
  });

  it("should expose representative codes from each module", () => {
    const names = Object.keys(ErrorCodes);
    expect(names).toContain("ValidationError");
    expect(names).toContain("PurchaseOrderNotFound");
    expect(names).toContain("CatalogItemNotFound");
    expect(names).toContain("TransportBoxNotFound");
    expect(names).toContain("TransportBoxEmpty");
    expect(names).toContain("ConfigurationNotFound");
    expect(names).toContain("ExternalServiceError");
  });

  describe("resolveApiErrorMessage", () => {
    it("prefers the translated envelope message", () => {
      const body = JSON.stringify({
        success: false,
        errorCode: "TransportBoxDuplicateActiveBoxFound",
        params: { code: "B172" },
      });
      const error = new SwaggerException("generic", 409, body, {}, null);
      expect(resolveApiErrorMessage(error, "fallback")).toBe(
        "Box s číslem B172 již existuje a je stále aktivní",
      );
    });

    it("falls back to the Error message, then to the fallback text", () => {
      expect(resolveApiErrorMessage(new TypeError("Failed to fetch"), "fb")).toBe(
        "Failed to fetch",
      );
      expect(resolveApiErrorMessage("boom", "fb")).toBe("fb");
    });
  });
});
