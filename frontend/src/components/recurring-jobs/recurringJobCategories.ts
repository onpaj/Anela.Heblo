import { RecurringJobCategory, RecurringJobDto } from '../../api/hooks/useRecurringJobs';

/** Czech labels for the job categories shown as group headers. */
const CATEGORY_LABELS: Record<RecurringJobCategory, string> = {
  [RecurringJobCategory.Finance]: 'Účetnictví a platby',
  [RecurringJobCategory.Catalog]: 'Katalog a ceny',
  [RecurringJobCategory.Warehouse]: 'Sklad a expedice',
  [RecurringJobCategory.Marketing]: 'Marketing',
  [RecurringJobCategory.Content]: 'Obsah a AI',
  [RecurringJobCategory.DataQuality]: 'Kontroly dat',
  [RecurringJobCategory.Attendance]: 'Docházka',
  [RecurringJobCategory.Integrations]: 'Integrace',
  [RecurringJobCategory.Uncategorized]: 'Nezařazeno',
};

/** Order in which category groups are rendered. Unknown categories sort last. */
const CATEGORY_DISPLAY_ORDER: RecurringJobCategory[] = [
  RecurringJobCategory.Finance,
  RecurringJobCategory.Catalog,
  RecurringJobCategory.Warehouse,
  RecurringJobCategory.Marketing,
  RecurringJobCategory.Content,
  RecurringJobCategory.DataQuality,
  RecurringJobCategory.Attendance,
  RecurringJobCategory.Integrations,
  RecurringJobCategory.Uncategorized,
];

/** Group key for jobs that have a stored row but no implementation registered in this environment. */
export const UNREGISTERED_GROUP = 'Unregistered' as const;

export type RecurringJobGroupKey = RecurringJobCategory | typeof UNREGISTERED_GROUP;

export const UNREGISTERED_GROUP_LABEL = 'Neaktivní v tomto prostředí';

export const UNREGISTERED_JOB_HINT =
  'Úloha není v tomto prostředí registrována (adaptér není nakonfigurován nebo byla úloha odstraněna z kódu).';

/** Only an explicit `false` means unregistered; a missing flag keeps the job in its category. */
export const isJobUnregistered = (job: RecurringJobDto): boolean => job.isRegistered === false;

export const getCategoryLabel = (category: RecurringJobGroupKey): string =>
  category === UNREGISTERED_GROUP
    ? UNREGISTERED_GROUP_LABEL
    : CATEGORY_LABELS[category] ?? CATEGORY_LABELS[RecurringJobCategory.Uncategorized];

/**
 * Maps a category the client doesn't know (e.g. one added on the backend before the
 * client was regenerated) to Uncategorized, so its jobs are still rendered.
 */
const resolveCategory = (category?: RecurringJobCategory): RecurringJobCategory =>
  category && category in CATEGORY_LABELS ? category : RecurringJobCategory.Uncategorized;

interface RecurringJobCategoryGroup {
  category: RecurringJobGroupKey;
  jobs: RecurringJobDto[];
}

/** Lower-cases and strips diacritics, so "uctovani" matches "Účtování". */
const normalizeForSearch = (value: string): string =>
  value.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLowerCase();

/**
 * Case- and diacritics-insensitive match of the search term against the job's display name,
 * technical name and description. An empty term matches everything.
 */
export const matchesJobSearch = (job: RecurringJobDto, searchTerm: string): boolean => {
  const term = normalizeForSearch(searchTerm.trim());
  if (!term) return true;

  return [job.displayName, job.jobName, job.description]
    .some((field) => field != null && normalizeForSearch(field).includes(term));
};

/**
 * Filters jobs by the search term and groups the survivors by category,
 * in CATEGORY_DISPLAY_ORDER. Unregistered jobs are never mixed into a category: they form a
 * separate group at the bottom. Groups with no matching job are omitted.
 */
export const groupJobsByCategory = (
  jobs: RecurringJobDto[],
  searchTerm: string
): RecurringJobCategoryGroup[] => {
  const matching = jobs.filter((job) => matchesJobSearch(job, searchTerm));

  const registered = matching.filter((job) => !isJobUnregistered(job));
  const unregistered = matching.filter(isJobUnregistered);

  const groups: RecurringJobCategoryGroup[] = CATEGORY_DISPLAY_ORDER
    .map((category) => ({
      category,
      jobs: registered.filter(
        (job) => resolveCategory(job.category) === category
      ),
    }))
    .filter((group) => group.jobs.length > 0);

  if (unregistered.length > 0) {
    groups.push({ category: UNREGISTERED_GROUP, jobs: unregistered });
  }

  return groups;
};
