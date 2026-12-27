import { useInfiniteQuery } from '@tanstack/react-query';
import { getApiV1OrdersInfiniteOptions } from '../../shared/api/generated/@tanstack/react-query.gen';
import type { OrderStatus } from '../../shared/api/generated/types.gen';
import { useAppDispatch, useAppSelector } from '../../app/store/store';
import { setSearchQuery } from '../../app/store/ordersUiSlice';
import { useDebounce } from '../../shared/hooks/useDebounce.ts';

const STATUS_LABELS: Record<OrderStatus, { label: string; className: string }> = {
  0: { label: 'Pending (In Queue)', className: 'order-status-pending' },
  1: { label: 'Processing...', className: 'order-status-processing' },
  2: { label: 'Completed', className: 'order-status-completed' },
  3: { label: 'Failed (DLQ)', className: 'order-status-failed' },
};

export function OrdersList() {
  const dispatch = useAppDispatch();
  const searchQuery = useAppSelector((state) => state.ordersUi.searchQuery);
  const debouncedSearch = useDebounce(searchQuery, 300);
  const { queryFn, queryKey } = getApiV1OrdersInfiniteOptions({
    query: {
      pageSize: 10,
      search: debouncedSearch || undefined,
    },
  });

  const {
    data,
    isLoading,
    isError,
    fetchNextPage,
    hasNextPage,
    isFetchingNextPage,
  } = useInfiniteQuery({
    queryFn,
    queryKey,
    initialPageParam: {},
    getNextPageParam: (lastPage) =>
      lastPage.hasMore ? (lastPage.nextCursor ?? undefined) : undefined,
  });

  const allOrders = data?.pages.flatMap((page) => page.items ?? []) ?? [];

  return (
    <div>
      {/* Search input controlled via Redux Toolkit */}
      <div className="orders-search">
        <input
          type="text"
          value={searchQuery}
          onChange={(e) => dispatch(setSearchQuery(e.target.value))}
          placeholder="Search by customer name..."
          className="orders-search-input"
        />
      </div>

      {isLoading && <p>Loading orders...</p>}
      {isError && <p className="orders-error">Failed to load orders from API.</p>}

      {!isLoading && allOrders.length === 0 && <p>No orders found.</p>}

      {allOrders.length > 0 && (
        <table className="orders-table">
          <thead>
            <tr>
              <th>Order ID (UUID v7)</th>
              <th>Customer</th>
              <th>Amount</th>
              <th>Status (Real-Time)</th>
              <th>Created (UTC)</th>
            </tr>
          </thead>
          <tbody>
            {allOrders.map((order) => {
              const statusInfo = STATUS_LABELS[order.status ?? 0];
              return (
                <tr key={order.id}>
                  <td className="order-id">
                    {order.id}
                  </td>
                  <td>{order.customerName}</td>
                  <td>${order.totalAmount == null ? '' : Number(order.totalAmount).toFixed(2)}</td>
                  <td className={`order-status ${statusInfo.className}`}>
                    {statusInfo.label}
                    {order.failureReason && (
                      <div className="order-failure-reason">
                        {order.failureReason}
                      </div>
                    )}
                  </td>
                  <td className="order-created-at">
                    {order.createdAtUtc ? new Date(order.createdAtUtc).toLocaleTimeString() : '-'}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}

      {hasNextPage && (
        <button
          onClick={() => fetchNextPage()}
          disabled={isFetchingNextPage}
          className="order-button load-more"
        >
          {isFetchingNextPage ? 'Loading more...' : 'Load More (Keyset Cursor)'}
        </button>
      )}
    </div>
  );
}
