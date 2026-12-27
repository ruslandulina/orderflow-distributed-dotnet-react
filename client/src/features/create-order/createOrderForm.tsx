import { useRef } from 'react';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { postApiV1OrdersMutation } from '../../shared/api/generated/@tanstack/react-query.gen';

// Works in both HTTPS (generateIdempotencyKey) and plain HTTP contexts (crypto.getRandomValues)
function generateIdempotencyKey(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }

  return '10000000-1000-4000-8000-100000000000'.replace(/[018]/g, (c) =>
    (+c ^ (crypto.getRandomValues(new Uint8Array(1))[0] & (15 >> (+c / 4)))).toString(16),
  );
}



// 1. Define runtime validation rules (similar to FluentValidation in .NET)
const createOrderSchema = z.object({
  customerName: z
    .string()
    .min(2, 'Customer name must be at least 2 characters')
    .max(200, 'Customer name is too long'),
  totalAmount: z
    .number({ error: 'Please enter a valid number' })
    .positive('Amount must be greater than 0'),
});

// 2. Infer TypeScript type directly from the Zod schema
type CreateOrderFormValues = z.infer<typeof createOrderSchema>;

export function CreateOrderForm() {
  const queryClient = useQueryClient();

  // Store idempotency key per submission attempt to prevent duplicate orders on network retries
  const idempotencyKeyRef = useRef<string>(generateIdempotencyKey());

  const {
    register,
    handleSubmit,
    reset,
    formState: { errors },
  } = useForm<CreateOrderFormValues>({
    resolver: zodResolver(createOrderSchema),
    defaultValues: {
      customerName: '',
      totalAmount: 1000,
    },
  });

  const createOrderMutation = useMutation({
    ...postApiV1OrdersMutation(),
    onSuccess: () => {
      // Generate a fresh key for the next new order
      idempotencyKeyRef.current = generateIdempotencyKey();
      reset();

      // Invalidate orders list to show the newly created Pending order immediately
      queryClient.invalidateQueries({
        predicate: (query) =>
          Array.isArray(query.queryKey) &&
          typeof query.queryKey[0] === 'object' &&
          query.queryKey[0] !== null &&
          '_id' in query.queryKey[0] &&
          String(query.queryKey[0]._id).includes('getApiV1Orders'),
      });
    },
  });

  const onSubmit = (data: CreateOrderFormValues) => {
    createOrderMutation.mutate({
      body: {
        customerName: data.customerName,
        totalAmount: data.totalAmount,
      },
      headers: {
        'Idempotency-Key': idempotencyKeyRef.current,
      },
    });
  };

  return (
    <form onSubmit={(event) => void handleSubmit(onSubmit)(event)} className="create-order-form">
      <div>
        <input
          {...register('customerName')}
          placeholder="Customer name (e.g. Acme Corp)"
          className="create-order-customer"
        />
        {errors.customerName && (
          <div className="form-error">
            {errors.customerName.message}
          </div>
        )}
      </div>

      <div>
        <input
          type="number"
          step="0.01"
          {...register('totalAmount', { valueAsNumber: true })}
          placeholder="Amount (try > 100000 for DLQ)"
          className="create-order-amount"
        />
        {errors.totalAmount && (
          <div className="form-error">
            {errors.totalAmount.message}
          </div>
        )}
      </div>

      <button type="submit" disabled={createOrderMutation.isPending} className="order-button">
        {createOrderMutation.isPending ? 'Sending...' : 'Create Order'}
      </button>
    </form>
  );
}
