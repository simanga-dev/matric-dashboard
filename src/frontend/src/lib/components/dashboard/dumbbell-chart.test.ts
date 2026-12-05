import { describe, expect, it } from 'vitest';
import {
	dumbbellChange,
	dumbbellDomain,
	formatSignedChange,
	sortDumbbellRows,
	truncateLabel,
	type DumbbellRow
} from './dumbbell-chart';

function row(key: string, a: number | null, b: number | null): DumbbellRow {
	return { key, label: key, a, b };
}

describe('dumbbell change', () => {
	it('rounds to one decimal and is null when either value is missing', () => {
		expect(dumbbellChange({ a: 61.24, b: 68.06 })).toBe(6.8);
		expect(dumbbellChange({ a: 70, b: 64.5 })).toBe(-5.5);
		expect(dumbbellChange({ a: null, b: 50 })).toBeNull();
		expect(dumbbellChange({ a: 50, b: null })).toBeNull();
	});

	it('never reports negative zero', () => {
		const change = dumbbellChange({ a: 50.04, b: 50 });
		expect(Object.is(change, 0)).toBe(true);
		expect(formatSignedChange(change ?? 1)).toBe('0.0');
	});

	it('formats changes with an explicit sign', () => {
		expect(formatSignedChange(6.8)).toBe('+6.8');
		expect(formatSignedChange(-2.1)).toBe('-2.1');
	});
});

describe('dumbbell domain', () => {
	it('pads and snaps to tens', () => {
		expect(dumbbellDomain([row('x', 42, 68), row('y', 55, null)])).toEqual([30, 80]);
	});

	it('clamps to 0-100', () => {
		expect(dumbbellDomain([row('x', 2, 99)])).toEqual([0, 100]);
	});

	it('widens close values to at least 20 points', () => {
		expect(dumbbellDomain([row('x', 55, 55)])).toEqual([50, 70]);
		expect(dumbbellDomain([row('x', 97, 98)])).toEqual([80, 100]);
	});

	it('falls back to the full scale without values', () => {
		expect(dumbbellDomain([])).toEqual([0, 100]);
		expect(dumbbellDomain([row('x', null, null)])).toEqual([0, 100]);
	});
});

describe('dumbbell sorting', () => {
	const rows = [
		row('Physics', 40, 60),
		row('Maths', 70, 65),
		row('Art', null, 90),
		row('Zulu', 50, null)
	];

	it('orders by the latest value with missing values last', () => {
		expect(sortDumbbellRows(rows, 'latest').map((r) => r.key)).toEqual([
			'Art',
			'Maths',
			'Physics',
			'Zulu'
		]);
	});

	it('orders by change with incomplete rows last, tied by label', () => {
		expect(sortDumbbellRows(rows, 'change').map((r) => r.key)).toEqual([
			'Physics',
			'Maths',
			'Art',
			'Zulu'
		]);
	});

	it('does not mutate the input', () => {
		const copy = [...rows];
		sortDumbbellRows(rows, 'latest');
		expect(rows).toEqual(copy);
	});
});

describe('label truncation', () => {
	it('keeps short labels and ellipsises long ones', () => {
		expect(truncateLabel('Mathematics', 12)).toBe('Mathematics');
		expect(truncateLabel('Mathematical Literacy', 12)).toBe('Mathematica…');
		expect(truncateLabel('Life Orientation', 6)).toBe('Life…');
	});
});
