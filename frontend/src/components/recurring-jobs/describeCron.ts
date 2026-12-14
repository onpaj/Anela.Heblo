import cronstrue from 'cronstrue';

const INVALID_CRON_TEXT = 'Neplatný výraz CRON';

export interface CronDescription {
  isValid: boolean;
  text: string;
}

/**
 * Translates a CRON expression into a human-readable English sentence,
 * e.g. "0 * * * 6" -> "Every hour, only on Saturday".
 * Returns null for an empty expression.
 */
export function describeCron(
  cronExpression: string | null | undefined,
  timeZoneId?: string | null
): CronDescription | null {
  const expression = cronExpression?.trim();
  if (!expression) return null;

  try {
    const text = cronstrue.toString(expression, {
      use24HourTimeFormat: true,
    });
    return { isValid: true, text: timeZoneId ? `${text} (${timeZoneId})` : text };
  } catch {
    return { isValid: false, text: INVALID_CRON_TEXT };
  }
}
