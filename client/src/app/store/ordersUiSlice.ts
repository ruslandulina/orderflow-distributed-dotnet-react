import { createSlice, type PayloadAction } from '@reduxjs/toolkit';

interface OrdersUiState {
  searchQuery: string;
  selectedOrderId: string | null;
}

const initialState: OrdersUiState = {
  searchQuery: '',
  selectedOrderId: null,
};

const ordersUiSlice = createSlice({
  name: 'ordersUi',
  initialState,
  reducers: {
    setSearchQuery(state, action: PayloadAction<string>) {
      state.searchQuery = action.payload;
    },
    selectOrder(state, action: PayloadAction<string | null>) {
      state.selectedOrderId = action.payload;
    },
  },
});

export const { setSearchQuery, selectOrder } = ordersUiSlice.actions;
export default ordersUiSlice.reducer;
