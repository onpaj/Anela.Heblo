import React from 'react';
import { render, screen } from '@testing-library/react';
import '@testing-library/jest-dom';
import KnowledgeBaseSearchAskTab from '../KnowledgeBaseSearchAskTab';
import {
  useKnowledgeBaseAskMutation,
  useSubmitFeedbackMutation,
} from '../../../api/hooks/useKnowledgeBase';
import { RecommendationMatchKind } from '../../../api/generated/api-client';

jest.mock('../../../api/hooks/useKnowledgeBase', () => ({
  useKnowledgeBaseAskMutation: jest.fn(),
  useSubmitFeedbackMutation: jest.fn(),
}));

jest.mock('react-markdown', () => ({
  __esModule: true,
  default: ({ children }: { children: string }) => <div>{children}</div>,
}));

jest.mock('../ChunkDetailModal', () => ({
  __esModule: true,
  default: () => null,
}));

jest.mock('../../feedback/RagFeedbackForm', () => ({
  __esModule: true,
  default: () => null,
}));

const mockAsk = useKnowledgeBaseAskMutation as jest.Mock;
const mockFeedback = useSubmitFeedbackMutation as jest.Mock;

const answerWith = (recommendations: unknown[]) => ({
  id: 'log-1',
  answer: 'Odpověď',
  sources: [],
  recommendations,
});

const arrange = (recommendations: unknown[]) => {
  mockFeedback.mockReturnValue({ mutate: jest.fn(), isPending: false, isSuccess: false });
  mockAsk.mockReturnValue({
    mutate: jest.fn(),
    isPending: false,
    isError: false,
    data: answerWith(recommendations),
  });
  render(<KnowledgeBaseSearchAskTab />);
};

describe('KnowledgeBaseSearchAskTab recommendations', () => {
  test('renders used recommendations with match value', () => {
    arrange([
      {
        id: 7,
        productFamily: 'Dermacare',
        excerpt: 'Doporučte krém na suchou pokožku.',
        matchedOn: RecommendationMatchKind.Tag,
        matchedValue: 'atopie',
      },
    ]);

    expect(screen.getByText('Doporučení (1)')).toBeInTheDocument();
    expect(screen.getByText(/Řada Dermacare/)).toBeInTheDocument();
    expect(screen.getByText(/shoda na atopie/)).toBeInTheDocument();
    expect(screen.getByText('Doporučte krém na suchou pokožku.')).toBeInTheDocument();
  });

  test('hides recommendation section when none', () => {
    arrange([]);

    expect(screen.queryByText(/Doporučení/)).not.toBeInTheDocument();
  });
});
