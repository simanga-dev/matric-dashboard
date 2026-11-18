/**
 * Pure helpers for the dumbbell chart: change between the two series, the
 * auto-fitted value domain, row ordering and label truncation.
 */

/** One chart row with an earlier value `a` and a later value `b` on the same scale. */
export interface DumbbellRow {
	key: string;
	label: string;
	a: number | null;
	b: number | null;
	/** Optional resolved link for the row, e.g. a subject's detail page. */
	href?: string;
	/** Short text shown in the change column when there is no change to show, e.g. "new". */
	note?: string;
}

/** Row ordering: by the later value, or by the change from `a` to `b`. */
export type DumbbellSort = 'latest' | 'change';

/** Change from `a` to `b`, rounded to one decimal, or null when either value is missing. */
export function dumbbellChange(row: Pick<DumbbellRow, 'a' | 'b'>): number | null {
	if (row.a === null || row.b === null) return null;
	const change = Math.round((row.b - row.a) * 10) / 10;
	// Avoid "-0.0" for changes that round to zero.
	return change === 0 ? 0 : change;
}

/** Formats a change with an explicit sign, e.g. "+6.8", "-2.1" or "0.0". */
export function formatSignedChange(change: number): string {
	return `${change > 0 ? '+' : change < 0 ? '-' : ''}${Math.abs(change).toFixed(1)}`;
}

/**
 * Value domain fitted to the rows: padded by `padding`, snapped outwards to
 * multiples of 10, clamped to 0-100 and at least 20 wide so close values
 * still read as distinct dots. Falls back to 0-100 when there are no values.
 */
export function dumbbellDomain(rows: DumbbellRow[], padding = 5): [number, number] {
	const values = rows
		.flatMap((row) => [row.a, row.b])
		.filter((value): value is number => value !== null && Number.isFinite(value));
	if (values.length === 0) return [0, 100];

	let min = Math.max(0, Math.floor((Math.min(...values) - padding) / 10) * 10);
	let max = Math.min(100, Math.ceil((Math.max(...values) + padding) / 10) * 10);
	// Padding and snapping guarantee a span of at least 10, so one step widens it to 20.
	if (max - min < 20) {
		if (max <= 90) max += 10;
		else min = max - 20;
	}
	return [min, max];
}

/**
 * Orders rows highest first by the later value (`latest`) or by the change
 * (`change`). Rows without a value for the chosen order go last; ties fall
 * back to the label so the order is stable.
 */
export function sortDumbbellRows(rows: DumbbellRow[], sort: DumbbellSort): DumbbellRow[] {
	const metric = (row: DumbbellRow) => (sort === 'latest' ? row.b : dumbbellChange(row));
	return [...rows].sort((left, right) => {
		const l = metric(left);
		const r = metric(right);
		if (l === null && r !== null) return 1;
		if (r === null && l !== null) return -1;
		if (l !== null && r !== null && l !== r) return r - l;
		return left.label.localeCompare(right.label);
	});
}

/** Shortens a label to `maxChars` with a trailing ellipsis when it does not fit. */
export function truncateLabel(label: string, maxChars: number): string {
	if (label.length <= maxChars) return label;
	return `${label.slice(0, Math.max(1, maxChars - 1)).trimEnd()}…`;
}
