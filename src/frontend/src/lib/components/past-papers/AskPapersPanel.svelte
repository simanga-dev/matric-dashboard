<script lang="ts">
	import { resolve } from '$app/paths';
	import * as Card from '$lib/components/ui/card';
	import { Button } from '$lib/components/ui/button';
	import { askPastPapers, type AskPastPapersFailure } from '$lib/api/past-papers';
	import * as m from '$lib/paraglide/messages';
	import type { AskPastPapersInput, PastPaper, PastPaperAnswer } from '$lib/types/past-papers';
	import { LoaderCircle, LogIn, Sparkles } from '@lucide/svelte';
	import { paperLabel, parseAnswer, sessionLabels } from './papers';

	interface Props {
		/** Whether a user is signed in; asking needs an account. */
		signedIn: boolean;
		/** Whether the signed-in user holds the past_papers.ask permission. */
		canAsk: boolean;
		/** Pre-fills the question, e.g. from the search box. */
		initialQuestion?: string;
		/** Filters that scope which papers the answer may draw on. */
		scope: Omit<AskPastPapersInput, 'question'>;
		onOpen: (paper: PastPaper, page: number | null) => void;
	}

	let { signedIn, canAsk: allowed, initialQuestion = '', scope, onOpen }: Props = $props();

	const MIN_LENGTH = 5;
	const MAX_LENGTH = 500;

	let question = $derived(initialQuestion);
	let pending = $state(false);
	let result = $state<PastPaperAnswer | null>(null);
	let failure = $state<AskPastPapersFailure | null>(null);

	const trimmed = $derived(question.trim());
	const canAsk = $derived(!pending && trimmed.length >= MIN_LENGTH);
	const citations = $derived(new Map((result?.citations ?? []).map((c) => [c.index, c])));
	const segments = $derived(result ? parseAnswer(result.answer, new Set(citations.keys())) : []);

	const failureMessages: Record<AskPastPapersFailure, () => string> = {
		unauthorized: m.pastPapers_ask_errorUnauthorized,
		forbidden: m.pastPapers_ask_errorForbidden,
		rateLimited: m.pastPapers_ask_errorRateLimited,
		unavailable: m.pastPapers_ask_errorUnavailable,
		invalid: m.pastPapers_ask_errorInvalid,
		failed: m.pastPapers_ask_errorFailed
	};

	async function ask(event: SubmitEvent) {
		event.preventDefault();
		if (!canAsk) return;
		pending = true;
		failure = null;
		const outcome = await askPastPapers({ ...scope, question: trimmed });
		pending = false;
		if (outcome.ok) {
			result = outcome.answer;
		} else {
			result = null;
			failure = outcome.reason;
		}
	}

	function sourceLabel(paper: PastPaper, page: number): string {
		return `${paper.subject} ${paperLabel(paper)}, ${sessionLabels[paper.session]} ${paper.year}, ${m.pastPapers_content_page({ page })}`;
	}
</script>

<Card.Root class="gap-3 py-4">
	<Card.Header class="px-4">
		<Card.Title class="flex items-center gap-2 text-sm">
			<Sparkles class="size-4 text-primary" aria-hidden="true" />
			{m.pastPapers_ask_title()}
		</Card.Title>
		<Card.Description class="text-xs">{m.pastPapers_ask_description()}</Card.Description>
	</Card.Header>

	<Card.Content class="space-y-3 px-4">
		{#if !signedIn}
			<div class="flex flex-wrap items-center justify-between gap-2 rounded-md border p-3 text-xs">
				<p class="text-muted-foreground">{m.pastPapers_ask_signInPrompt()}</p>
				<Button variant="outline" size="sm" class="h-7 gap-1.5 text-xs" href={resolve('/login')}>
					<LogIn class="size-3.5" />
					{m.pastPapers_ask_signIn()}
				</Button>
			</div>
		{:else if !allowed}
			<p class="rounded-md border p-3 text-xs text-muted-foreground">
				{m.pastPapers_ask_noPermission()}
			</p>
		{:else}
			<form class="flex flex-col gap-2 sm:flex-row sm:items-start" onsubmit={ask}>
				<label class="sr-only" for="ask-question">{m.pastPapers_ask_label()}</label>
				<textarea
					id="ask-question"
					rows="2"
					maxlength={MAX_LENGTH}
					placeholder={m.pastPapers_ask_placeholder()}
					bind:value={question}
					class="min-h-16 w-full resize-y rounded-md border bg-background px-2.5 py-2 text-xs outline-none placeholder:text-muted-foreground focus-visible:ring-2 focus-visible:ring-ring/50"
				></textarea>
				<Button type="submit" size="sm" class="w-full gap-1.5 sm:w-auto" disabled={!canAsk}>
					{#if pending}
						<LoaderCircle class="size-3.5 motion-safe:animate-spin" />
					{:else}
						<Sparkles class="size-3.5" />
					{/if}
					{m.pastPapers_ask_submit()}
				</Button>
			</form>

			{#if failure}
				<p class="text-xs text-destructive" role="alert">{failureMessages[failure]()}</p>
			{/if}

			{#if result}
				<div class="space-y-3 rounded-md border bg-muted/30 p-3" aria-live="polite">
					<p class="text-sm leading-6 whitespace-pre-line">
						{#each segments as segment, i (i)}
							{#if segment.kind === 'text'}
								{segment.text}
							{:else}
								{@const source = citations.get(segment.index)}
								{#if source}
									<button
										type="button"
										class="mx-0.5 inline-flex h-5 min-w-5 items-center justify-center rounded-[4px] bg-primary/15 px-1 align-baseline text-[10px] font-semibold text-primary tabular-nums hover:bg-primary/25"
										onclick={() => onOpen(source.paper, source.pageNumber)}
										aria-label={m.pastPapers_ask_openSource({
											source: sourceLabel(source.paper, source.pageNumber)
										})}
									>
										{segment.index}
									</button>
								{/if}
							{/if}
						{/each}
					</p>

					{#if result.citations.length > 0}
						<div>
							<p class="mb-1 text-[11px] font-medium text-muted-foreground">
								{m.pastPapers_ask_sources()}
							</p>
							<ol class="space-y-0.5 text-xs">
								{#each result.citations as citation (citation.index)}
									<li>
										<button
											type="button"
											class="text-start text-muted-foreground hover:text-foreground hover:underline"
											onclick={() => onOpen(citation.paper, citation.pageNumber)}
										>
											<span class="font-semibold tabular-nums">[{citation.index}]</span>
											{sourceLabel(citation.paper, citation.pageNumber)}
										</button>
									</li>
								{/each}
							</ol>
						</div>
					{/if}
					<p class="text-[10px] text-muted-foreground">{m.pastPapers_ask_disclaimer()}</p>
				</div>
			{/if}
		{/if}
	</Card.Content>
</Card.Root>
