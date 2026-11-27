# Today: third-party widget touch regression

Use Notification Widget (the reported provider) or a test AppWidgetProvider
with a RemoteViews collection containing more rows than fit. Add enough cards
to Today to make the outer page scrollable too. Use synthetic notifications
or list rows. Compare the baseline and candidate with identical widget sizes.

1. With Today settled away from a page edge, start a vertical drag on a widget
   row that has more rows in the requested direction. Verify rows move while
   a fixed Today card or the outer scroll position stays put. Repeat both ways.
2. At a widget edge, lift and start a new drag toward the exhausted direction.
   Verify the outer page scrolls if it has room. Also drag on a widget header,
   blank page space, and a static or short widget; Today should scroll.
3. Fling Today from outside the widget, then begin a drag on visible scrollable
   rows while Today is moving. The new gesture should stop the outer fling and
   reach the widget, rather than being consumed just to stop the page.
4. Verify a widget row tap still acts once, the card header tap/long press
   still works, and a clearly horizontal gesture still changes home pages.
5. Cancel a drag or lift at a widget boundary, then start a fresh gesture
   outside the widget to confirm Today does not retain gesture ownership.

Neither a standard View inside a widget card nor a unit test of direction
math substitutes for a real RemoteViews widget running in AppWidgetHostView.
