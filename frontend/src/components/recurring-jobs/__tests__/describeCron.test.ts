import { describeCron } from '../describeCron';

describe('describeCron', () => {
  test('describes a daily schedule in English with 24-hour time', () => {
    expect(describeCron('30 1 * * *')).toEqual({ isValid: true, text: 'At 01:30' });
  });

  test('describes a six-field (seconds) Hangfire expression', () => {
    expect(describeCron('0 0 2 * * *')).toEqual({ isValid: true, text: 'At 02:00' });
  });

  test('appends the time zone when provided', () => {
    expect(describeCron('30 1 * * *', 'Europe/Prague')).toEqual({
      isValid: true,
      text: 'At 01:30 (Europe/Prague)',
    });
  });

  test('returns invalid result for a malformed expression', () => {
    expect(describeCron('nonsense')).toEqual({ isValid: false, text: 'Neplatný výraz CRON' });
  });

  test('returns null for an empty expression', () => {
    expect(describeCron('')).toBeNull();
    expect(describeCron(undefined)).toBeNull();
    expect(describeCron('   ')).toBeNull();
  });
});
