// Test code: never read by the resilience analysis.
services.AddHttpClient("PaymentApi").AddStandardResilienceHandler(o => o.Retry.MaxRetryAttempts = 99);
