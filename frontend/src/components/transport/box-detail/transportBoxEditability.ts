export type TransportBoxEditableField = "items" | "notes" | "boxNumber";

// Check if form fields should be editable for the given box state
export const isFormEditable = (
  state: string | undefined,
  fieldType: TransportBoxEditableField,
): boolean => {
  // Notes can always be edited regardless of box state
  if (fieldType === "notes") {
    return true;
  }

  if (state === "New") {
    return fieldType === "boxNumber";
  } else if (state === "Opened") {
    return fieldType === "items";
  }
  return false;
};
