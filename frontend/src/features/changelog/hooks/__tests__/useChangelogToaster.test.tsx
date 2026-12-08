/**
 * Unit tests for useChangelogToaster and useAutoChangelogToaster hooks
 * Anela.Heblo - Automatic Changelog Generation and Display System
 */

import { renderHook, act } from '@testing-library/react';
import {
  useChangelogToaster,
  useAutoChangelogToaster,
} from '../useChangelogToaster';
import { ChangelogEntry } from '../../types';
import {
  isNewVersion as mockIsNewVersion,
  markVersionAsSeen as mockMarkVersionAsSeen,
} from '../../utils/version-tracking';

jest.mock('../../utils/version-tracking', () => ({
  isNewVersion: jest.fn(),
  markVersionAsSeen: jest.fn(),
}));

const isNewVersionMock = mockIsNewVersion as jest.MockedFunction<
  typeof mockIsNewVersion
>;
const markVersionAsSeenMock = mockMarkVersionAsSeen as jest.MockedFunction<
  typeof mockMarkVersionAsSeen
>;

const mockChanges: ChangelogEntry[] = [
  {
    type: 'funkce',
    title: 'New feature',
    description: 'Description of new feature',
    source: 'commit',
    hash: 'abc123',
  },
];

describe('useChangelogToaster', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    isNewVersionMock.mockReturnValue(false);
  });

  it('starts hidden and does not mark any version as seen on mount', () => {
    const { result } = renderHook(() => useChangelogToaster());

    expect(result.current.toaster.isVisible).toBe(false);
    expect(result.current.toaster.version).toBeUndefined();
    expect(markVersionAsSeenMock).not.toHaveBeenCalled();
  });

  it('showToaster makes the toaster visible with version and changes', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.showToaster('1.2.0', mockChanges);
    });

    expect(result.current.toaster).toEqual({
      isVisible: true,
      version: '1.2.0',
      changes: mockChanges,
      isAutoHiding: false,
    });
    expect(markVersionAsSeenMock).not.toHaveBeenCalled();
  });

  it('hideToaster while a version is shown marks that version as seen', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.showToaster('1.2.0', mockChanges);
    });
    act(() => {
      result.current.hideToaster();
    });

    expect(markVersionAsSeenMock).toHaveBeenCalledWith('1.2.0');
    expect(result.current.toaster).toEqual({
      isVisible: false,
      isAutoHiding: false,
      version: undefined,
      changes: undefined,
    });
  });

  it('hiding the toaster via state change marks the version exactly once (no double-mark from effect)', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.showToaster('1.2.0', mockChanges);
    });
    act(() => {
      result.current.hideToaster();
    });

    // hideToaster clears the version together with isVisible, so the
    // "mark on hide" effect must not mark the same version a second time.
    expect(markVersionAsSeenMock).toHaveBeenCalledTimes(1);
    expect(markVersionAsSeenMock).toHaveBeenCalledWith('1.2.0');
  });

  it('hideToaster without a shown version does not mark anything', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.hideToaster();
    });

    expect(markVersionAsSeenMock).not.toHaveBeenCalled();
  });

  it('markVersionAsSeen callback delegates to version tracking', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.markVersionAsSeen('2.0.0');
    });

    expect(markVersionAsSeenMock).toHaveBeenCalledWith('2.0.0');
  });

  it('markVersionAsSeen callback swallows storage errors', () => {
    const consoleError = jest
      .spyOn(console, 'error')
      .mockImplementation(() => {});
    markVersionAsSeenMock.mockImplementationOnce(() => {
      throw new Error('storage full');
    });
    const { result } = renderHook(() => useChangelogToaster());

    expect(() => result.current.markVersionAsSeen('2.0.0')).not.toThrow();
    expect(consoleError).toHaveBeenCalled();
    consoleError.mockRestore();
  });

  it('isNewVersion delegates to version tracking and returns false on error', () => {
    const consoleError = jest
      .spyOn(console, 'error')
      .mockImplementation(() => {});
    const { result } = renderHook(() => useChangelogToaster());

    isNewVersionMock.mockReturnValueOnce(true);
    expect(result.current.isNewVersion('1.2.0')).toBe(true);
    expect(isNewVersionMock).toHaveBeenCalledWith('1.2.0');

    isNewVersionMock.mockImplementationOnce(() => {
      throw new Error('boom');
    });
    expect(result.current.isNewVersion('1.2.0')).toBe(false);
    consoleError.mockRestore();
  });
});

describe('useAutoChangelogToaster', () => {
  beforeEach(() => {
    jest.clearAllMocks();
  });

  it('shows the toaster with version and changes when the version is new', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() =>
      useAutoChangelogToaster('1.2.0', mockChanges)
    );

    expect(isNewVersionMock).toHaveBeenCalledWith('1.2.0');
    expect(result.current.toaster.isVisible).toBe(true);
    expect(result.current.toaster.version).toBe('1.2.0');
    expect(result.current.toaster.changes).toBe(mockChanges);
  });

  it('does not show the toaster when the version was already seen', () => {
    isNewVersionMock.mockReturnValue(false);

    const { result } = renderHook(() =>
      useAutoChangelogToaster('1.2.0', mockChanges)
    );

    expect(isNewVersionMock).toHaveBeenCalledWith('1.2.0');
    expect(result.current.toaster.isVisible).toBe(false);
    expect(result.current.toaster.version).toBeUndefined();
  });

  it('does not show the toaster when currentVersion is undefined', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() =>
      useAutoChangelogToaster(undefined, mockChanges)
    );

    expect(isNewVersionMock).not.toHaveBeenCalled();
    expect(result.current.toaster.isVisible).toBe(false);
  });

  it('does not show the toaster when there are no changes', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() => useAutoChangelogToaster('1.2.0', []));

    expect(isNewVersionMock).not.toHaveBeenCalled();
    expect(result.current.toaster.isVisible).toBe(false);
  });

  it('shows the toaster once currentVersion becomes available', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result, rerender } = renderHook(
      ({ version }: { version?: string }) =>
        useAutoChangelogToaster(version, mockChanges),
      { initialProps: { version: undefined as string | undefined } }
    );

    expect(result.current.toaster.isVisible).toBe(false);

    rerender({ version: '1.3.0' });

    expect(result.current.toaster.isVisible).toBe(true);
    expect(result.current.toaster.version).toBe('1.3.0');
  });

  it('marks the auto-shown version as seen when the user hides it', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() =>
      useAutoChangelogToaster('1.2.0', mockChanges)
    );

    act(() => {
      result.current.hideToaster();
    });

    expect(markVersionAsSeenMock).toHaveBeenCalledWith('1.2.0');
    expect(result.current.toaster.isVisible).toBe(false);
  });
});
