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

const changes: ChangelogEntry[] = [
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
    console.error = jest.fn();
  });

  it('starts hidden and does not mark any version as seen', () => {
    const { result } = renderHook(() => useChangelogToaster());

    expect(result.current.toaster.isVisible).toBe(false);
    expect(result.current.toaster.version).toBeUndefined();
    expect(markVersionAsSeenMock).not.toHaveBeenCalled();
  });

  it('showToaster makes the toaster visible with version and changes', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.showToaster('1.2.0', changes);
    });

    expect(result.current.toaster).toEqual({
      isVisible: true,
      version: '1.2.0',
      changes,
      isAutoHiding: false,
    });
    expect(markVersionAsSeenMock).not.toHaveBeenCalled();
  });

  it('hideToaster while a version is shown marks that version as seen exactly once', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.showToaster('1.2.0', changes);
    });
    act(() => {
      result.current.hideToaster();
    });

    expect(markVersionAsSeenMock).toHaveBeenCalledWith('1.2.0');
    // The hide-effect must not cause a second (double) mark
    expect(markVersionAsSeenMock).toHaveBeenCalledTimes(1);
    expect(result.current.toaster).toEqual({
      isVisible: false,
      isAutoHiding: false,
      version: undefined,
      changes: undefined,
    });
  });

  it('hideToaster with no version shown does not mark anything as seen', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.hideToaster();
    });

    expect(markVersionAsSeenMock).not.toHaveBeenCalled();
    expect(result.current.toaster.isVisible).toBe(false);
  });

  it('markVersionAsSeen callback delegates to version tracking', () => {
    const { result } = renderHook(() => useChangelogToaster());

    act(() => {
      result.current.markVersionAsSeen('2.0.0');
    });

    expect(markVersionAsSeenMock).toHaveBeenCalledWith('2.0.0');
  });

  it('markVersionAsSeen callback swallows tracking errors', () => {
    markVersionAsSeenMock.mockImplementationOnce(() => {
      throw new Error('storage full');
    });
    const { result } = renderHook(() => useChangelogToaster());

    expect(() => result.current.markVersionAsSeen('2.0.0')).not.toThrow();
    expect(console.error).toHaveBeenCalled();
  });

  it('isNewVersion delegates to version tracking', () => {
    isNewVersionMock.mockReturnValueOnce(true).mockReturnValueOnce(false);
    const { result } = renderHook(() => useChangelogToaster());

    expect(result.current.isNewVersion('1.2.0')).toBe(true);
    expect(result.current.isNewVersion('1.1.0')).toBe(false);
    expect(isNewVersionMock).toHaveBeenCalledWith('1.2.0');
    expect(isNewVersionMock).toHaveBeenCalledWith('1.1.0');
  });

  it('isNewVersion returns false when version tracking throws', () => {
    isNewVersionMock.mockImplementationOnce(() => {
      throw new Error('broken storage');
    });
    const { result } = renderHook(() => useChangelogToaster());

    expect(result.current.isNewVersion('1.2.0')).toBe(false);
    expect(console.error).toHaveBeenCalled();
  });
});

describe('useAutoChangelogToaster', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    console.error = jest.fn();
  });

  it('shows the toaster with version and changes for a new version', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() =>
      useAutoChangelogToaster('1.2.0', changes)
    );

    expect(isNewVersionMock).toHaveBeenCalledWith('1.2.0');
    expect(result.current.toaster).toEqual({
      isVisible: true,
      version: '1.2.0',
      changes,
      isAutoHiding: false,
    });
  });

  it('does not show the toaster for an already-seen version', () => {
    isNewVersionMock.mockReturnValue(false);

    const { result } = renderHook(() =>
      useAutoChangelogToaster('1.2.0', changes)
    );

    expect(isNewVersionMock).toHaveBeenCalledWith('1.2.0');
    expect(result.current.toaster.isVisible).toBe(false);
    expect(result.current.toaster.version).toBeUndefined();
  });

  it('does not check or show the toaster when currentVersion is undefined', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() =>
      useAutoChangelogToaster(undefined, changes)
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
        useAutoChangelogToaster(version, changes),
      { initialProps: { version: undefined as string | undefined } }
    );

    expect(result.current.toaster.isVisible).toBe(false);

    rerender({ version: '1.2.0' });

    expect(result.current.toaster.isVisible).toBe(true);
    expect(result.current.toaster.version).toBe('1.2.0');
  });

  it('closing an auto-shown toaster marks the version as seen', () => {
    isNewVersionMock.mockReturnValue(true);

    const { result } = renderHook(() =>
      useAutoChangelogToaster('1.2.0', changes)
    );

    act(() => {
      result.current.hideToaster();
    });

    expect(markVersionAsSeenMock).toHaveBeenCalledWith('1.2.0');
    expect(markVersionAsSeenMock).toHaveBeenCalledTimes(1);
    expect(result.current.toaster.isVisible).toBe(false);
  });
});
