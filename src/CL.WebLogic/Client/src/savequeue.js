/**
 * The order of instant saves of one setting (no DOM). At most one request is in flight; while it is, only the newest
 * value waits, so answers cannot arrive out of order and a slider does not send every step.
 *
 * More than one control may save the setting: `save(value, from)` says which, and every callback gets that back. When
 * the value waiting is another control's, the one that was sent is told how its own save went before the next starts.
 * A control whose waiting value was replaced by another's, or not needed, is told at the end (`superseded`).
 *
 * `save(value, from, { own: true })` is an action of its own (a plain button): it waits its turn in order and is sent,
 * whatever comes after it.
 *
 * - success: the sent value (or the one the server answered with) is the confirmed one;
 * - failure with a newer value waiting: that value is sent, the control is left alone;
 * - failure otherwise: the control goes back to the confirmed value.
 *
 * `apply` also gets the value that was sent and the error, so the caller can leave a control alone that moved on meanwhile.
 *
 * @param {{ confirmed: any, send: (value: any, from?: any) => Promise<{ value?: any } | void>,
 *           apply: (value: any, detail: { sent: any, error: any, from?: any }) => void,
 *           state: (name: 'saving' | 'saved' | 'failed', detail: { value: any, confirmed: any, error?: any, from?: any, superseded?: boolean }) => void }} options
 */
export function createSaveQueue({ confirmed, send, apply, state }) {
  let active = false;
  let result = null;
  let waiting = [];
  /** Controls whose newest value was never sent, with that value. */
  const unsent = new Map();
  let current;
  let source;

  /** True while this control's value is on its way or waiting. */
  const pending = (from) => active && (source === from || waiting.some((entry) => entry.from === from));

  /** Tells a control how its value went; `replaced`: that value was never sent. */
  function end(error, from = source, value = current, replaced = false, sender = source) {
    const detail = { value, confirmed, error, from };
    if (error || !Object.is(detail.confirmed, value)) apply(detail.confirmed, { sent: value, error, from });
    // A value that was never sent is finished with what the server has now; the sender has the news of the request.
    if (replaced && !error) detail.value = detail.confirmed;
    if (from !== sender) detail.superseded = true;
    state(error ? 'failed' : 'saved', detail);
  }

  async function run(value, from) {
    current = value;
    source = from;
    let error;
    for (;;) {
      error = null;
      state('saving', { value: current, confirmed, from: source });
      try {
        const answer = await send(current, source);
        confirmed = answer && answer.value !== undefined ? answer.value : current;
      } catch (reason) {
        error = reason || new Error('The save failed.');
      }
      // A value the server has by now is not sent again, unless it is an action of its own.
      if (!error && waiting.length && !waiting[0].own && Object.is(waiting[0].value, confirmed)) {
        const skipped = waiting.shift();
        unsent.set(skipped.from, skipped.value);
      }
      if (!waiting.length) break;
      if (waiting[0].from !== source) end(error);
      // A callback above may have asked for something newer still: that has taken the place of what it replaces.
      ({ value: current, from: source } = waiting.shift());
      unsent.delete(source);
    }
    // Over before anyone is told: a save started from the callbacks below is a new one, not one that waits for this.
    active = false;
    const sender = source;
    const replaced = unsent.has(sender);
    const sent = replaced ? unsent.get(sender) : current;
    unsent.delete(sender);
    const others = [...unsent];
    unsent.clear();
    for (const [from, value] of others) {
      if (!pending(from)) end(error, from, value, true, sender); // one of the calls before may have saved it again
    }
    end(error, sender, sent, replaced, sender);
    return !error;
  }

  return {
    /** Saves value; resolves true when the last value was saved. */
    save(value, from, { own = false } = {}) {
      if (active) {
        waiting = waiting.filter((entry) => {
          const kept = entry.own && entry.from !== from;
          if (!kept && entry.from !== from) unsent.set(entry.from, entry.value);
          return kept;
        });
        unsent.delete(from);
        waiting.push({ value, from, own });
        return result;
      }
      active = true;
      let settle;
      result = new Promise((resolve, reject) => { settle = { resolve, reject }; });
      const mine = result; // run() may already start the next save before it returns
      run(value, from).then(settle.resolve, settle.reject);
      return mine;
    },
    get busy() {
      return active;
    },
    /** True while the newest value on its way or waiting is this control's. */
    newest(from) {
      return active && (waiting.length ? waiting.at(-1).from : source) === from;
    },
    /** A newer reading of what the server has (a control just rendered by it); ignored while a save is running. */
    adopt(value) {
      if (!active) confirmed = value;
    },
    get confirmed() {
      return confirmed;
    },
    /** What the control should show: the newest value on its way, or else the confirmed one. */
    get latest() {
      return waiting.length ? waiting.at(-1).value : active ? current : confirmed;
    }
  };
}
