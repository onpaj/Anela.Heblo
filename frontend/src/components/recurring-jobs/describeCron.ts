import cronstrue from 'cronstrue';

const INVALID_CRON_TEXT = 'Neplatný výraz CRON';
// The backend parses CRON with NCrontab's default format, which accepts exactly 5 fields.
const SUPPORTED_FIELD_COUNT = 5;

export interface CronDescription {
  isValid: boolean;
  text: string;
}

/**
 * Translates a CRON expression into a human-readable English sentence,
 * e.g. "0 * * * 6" -> "Every hour, only on Saturday".
 * Only 5-field expressions are valid, matching the backend parser.
 * Returns null for an empty expression.
 */
export function describeCron(
  cronExpression: string | null | undefined,
  timeZoneId?: string | null
): CronDescription | null {
  const expression = cronExpression?.trim();
  if (!expression) return null;
  if (expression.split(/\s+/).length !== SUPPORTED_FIELD_COUNT) {
    return { isValid: false, text: INVALID_CRON_TEXT };
  }

  try {
    const text = cronstrue.toString(expression, {
      use24HourTimeFormat: true,
    });
    return { isValid: true, text: timeZoneId ? `${text} (${timeZoneId})` : text };
  } catch {
    return { isValid: false, text: INVALID_CRON_TEXT };
  }
}
