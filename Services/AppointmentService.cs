using Microsoft.EntityFrameworkCore;
using NailDesignerAPI.DTOs;
using NailDesignerAPI.Models;

namespace NailDesignerAPI.Services {
    public class AppointmentService {
        private readonly AppDbContext _context;
        private readonly WhatsAppService _whatsAppService;

        public AppointmentService( AppDbContext context, WhatsAppService whatsAppService ) {
            _context = context;
            _whatsAppService = whatsAppService;
        }

        public async Task<ServiceResult<List<AppointmentDTO>>> GetAllAsync() {

            var appointment = await _context.Appointments
                .Include( a => a.Client )                   // loads the client data
                .Include( a => a.ServiceType )              // loads the service data
                .Include( a => a.AddOns )                   // loads the add-ons
                    .ThenInclude( ao => ao.ServiceAddOn )   // loads the data of each add-on
                .Select( a => new AppointmentDTO {
                    Id = a.Id,
                    ClientName = a.Client.Name,
                    ServiceTypeName = a.ServiceType.Name,
                    ServicePrice = a.ServicePrice,
                    Discount = a.Discount,
                    TotalPrice = a.TotalPrice,
                    Status = a.Status,
                    CancellationReason = a.CancellationReason,
                    CancellationNotes = a.CancellationNotes,
                    StartTime = a.StartTime,
                    EndTime = a.EndTime,
                    AddOns = a.AddOns
                        .Select( ao => new AppointmentAddOnItemDTO {
                            Name = ao.ServiceAddOn.Name,
                            Quantity = ao.Quantity,
                            UnitPrice = ao.UnitPrice,
                            TotalPrice = ao.TotalPrice
                        } ).ToList()
                } )
                .ToListAsync();

            return ServiceResult<List<AppointmentDTO>>.Ok( appointment );
        }

        public async Task<ServiceResult<AppointmentDTO>> GetByIdAsync( int id ) {

            var appointment = await _context.Appointments
                .Include( a => a.Client )                   // loads the client data
                .Include( a => a.ServiceType )              // loads the service data
                .Include( a => a.AddOns )                   // loads the add-ons
                    .ThenInclude( ao => ao.ServiceAddOn )   // loads the data of each add-on
                .Where( a => a.Id == id )
                .Select( a => new AppointmentDTO {
                    Id = a.Id,
                    ClientName = a.Client.Name,
                    ServiceTypeName = a.ServiceType.Name,
                    ServicePrice = a.ServicePrice,
                    Discount = a.Discount,
                    TotalPrice = a.TotalPrice,
                    Status = a.Status,
                    CancellationReason = a.CancellationReason,
                    CancellationNotes = a.CancellationNotes,
                    StartTime = a.StartTime,
                    EndTime = a.EndTime,
                    AddOns = a.AddOns
                        .Select( ao => new AppointmentAddOnItemDTO {
                            Name = ao.ServiceAddOn.Name,
                            Quantity = ao.Quantity,
                            UnitPrice = ao.UnitPrice,
                            TotalPrice = ao.TotalPrice,
                        } ).ToList()
                } )
                .FirstOrDefaultAsync();

            if( appointment == null )
                return ServiceResult<AppointmentDTO>.NotFound( "Agendamento não encontrado." );

            return ServiceResult<AppointmentDTO>.Ok( appointment );
        }

        public async Task<ServiceResult<AppointmentDTO>> CreateAsync( CreateAppointmentDTO dto ) {

            // step 1 - take the client from the database
            var client = await _context.Clients.FindAsync( dto.ClientId );

            if( client == null )
                return ServiceResult<AppointmentDTO>.NotFound( "Cliente não encontrado." );

            // step 2 — take the service type from the database
            var serviceType = await _context.ServiceTypes.FindAsync( dto.ServiceTypeId );

            if( serviceType == null )
                return ServiceResult<AppointmentDTO>.NotFound( "Serviço não encontrado." );

            // step 3 — take the add-ons from the database
            var addOnIds = dto.AddOns.Select( a => a.ServiceAddOnId ).ToList();
            var serviceAddOns = await _context.ServiceAddOns
                .Where( sa => addOnIds.Contains( sa.Id ) )
                .ToListAsync();

            // step 4 - calculate the EndTime
            int totalMinutes = serviceType.DurationMinutes;

            foreach( var addOn in serviceAddOns ) {
                totalMinutes += addOn.DurationMinutes;
            }

            DateTime endTime = dto.StartTime.AddMinutes( totalMinutes );

            // step 5 - validate overlaps
            bool hasConflict = await _context.Appointments
                .Where( a => a.Status != AppointmentStatus.Cancelled )
                .AnyAsync( a =>
                    dto.StartTime < a.EndTime &&
                    endTime > a.StartTime
                );

            if( hasConflict )
                return ServiceResult<AppointmentDTO>.Conflict( "Conflito de horário encontrado." );

            // step 5.5 - validate blocked times
            bool hasBlockedConflict = await _context.BlockedTimes
                .AnyAsync( b =>
                    dto.StartTime < b.EndTime &&
                    endTime > b.StartTime
                );

            if( hasBlockedConflict )
                return ServiceResult<AppointmentDTO>.Conflict( "Horário bloqueado. Verifique a disponibilidade." );

            // step 6 - calculate the totalPrice
            double totalPrice = serviceType.Price;

            foreach( var dtoAddOn in dto.AddOns ) {
                var serviceAddOn = serviceAddOns.First( sa => sa.Id == dtoAddOn.ServiceAddOnId );
                double addOnTotal = serviceAddOn.PricePerUnit * dtoAddOn.Quantity;
                totalPrice += addOnTotal;
            }

            totalPrice -= dto.Discount;

            // step 7 - save the appointment
            var appointment = new Appointment {
                ClientId = dto.ClientId,
                ServiceTypeId = dto.ServiceTypeId,
                StartTime = dto.StartTime,
                EndTime = endTime,
                ServicePrice = serviceType.Price,
                TotalPrice = totalPrice,
                Discount = dto.Discount,
                Status = AppointmentStatus.Scheduled
            };

            _context.Appointments.Add( appointment );
            await _context.SaveChangesAsync();

            // step 8 - save the add-ons
            foreach( var dtoAddOn in dto.AddOns ) {
                var serviceAddOn = serviceAddOns.First( sa => sa.Id == dtoAddOn.ServiceAddOnId );
                var appointmentAddOn = new AppointmentAddOn {
                    AppointmentId = appointment.Id,
                    ServiceAddOnId = serviceAddOn.Id,
                    Quantity = dtoAddOn.Quantity,
                    UnitPrice = serviceAddOn.PricePerUnit,
                    TotalPrice = serviceAddOn.PricePerUnit * dtoAddOn.Quantity
                };

                _context.AppointmentAddOns.Add( appointmentAddOn );
            }

            await _context.SaveChangesAsync();

            // stpe 9 - sends confirmation via WhatsApp
            await _whatsAppService.SendAppointmentConfirmationAsync(
                client.Phone,
                client.Name,
                appointment.StartTime,
                serviceType.Name
            );

            // step 10 - return the AppointmentDTO
            return ServiceResult<AppointmentDTO>.Created( new AppointmentDTO {
                Id = appointment.Id,
                ClientName = client.Name,
                ServiceTypeName = serviceType.Name,
                ServicePrice = appointment.ServicePrice,
                Discount = appointment.Discount,
                TotalPrice = appointment.TotalPrice,
                Status = appointment.Status,
                CancellationReason = appointment.CancellationReason,
                CancellationNotes = appointment.CancellationNotes,
                StartTime = appointment.StartTime,
                EndTime = appointment.EndTime,
                AddOns = dto.AddOns.Select( dtoAddOn => {
                    var serviceAddOn = serviceAddOns.First( sa => sa.Id == dtoAddOn.ServiceAddOnId );
                    return new AppointmentAddOnItemDTO {
                        Name = serviceAddOn.Name,
                        Quantity = dtoAddOn.Quantity,
                        UnitPrice = serviceAddOn.PricePerUnit,
                        TotalPrice = serviceAddOn.PricePerUnit * dtoAddOn.Quantity
                    };
                } ).ToList()
            } );
        }

        public async Task<ServiceResult<AppointmentDTO>> UpdateAsync( int id, UpdateAppointmentDTO dto ) {

            // step 1 - take the appointment from the database
            var appointment = await _context.Appointments
                .Include( a => a.Client )
                .FirstOrDefaultAsync( appointment => appointment.Id == id );

            if( appointment == null )
                return ServiceResult<AppointmentDTO>.NotFound( "Agendamento não encontrado." );

            // Keep the previous state to know what chaged
            var oldStart = appointment.StartTime;
            var oldStatus = appointment.Status;

            // Only active appointments take up a time slot
            bool needSlot = dto.Status == AppointmentStatus.Scheduled
                || dto.Status == AppointmentStatus.Confirmed;

            // step 2 - take the service type from the database
            var serviceType = await _context.ServiceTypes.FindAsync( dto.ServiceTypeId );

            if( serviceType == null )
                return ServiceResult<AppointmentDTO>.NotFound( "Serviço não encontrado." );

            // step 3 - take the add-ons from the database
            var addOnsId = dto.AddOns.Select( a => a.ServiceAddOnId ).ToList();
            var serviceAddOns = await _context.ServiceAddOns
                .Where( sa => addOnsId.Contains( sa.Id ) )
                .ToListAsync();

            // step 4 - calculate the EndTime
            int totalMinutes = serviceType.DurationMinutes;

            foreach( var addOn in serviceAddOns ) {
                totalMinutes += addOn.DurationMinutes;
            }

            DateTime endTime = dto.StartTime.AddMinutes( totalMinutes );

            if( needSlot ) {

                // step 5 - validate overlaps
                bool hasConflict = await _context.Appointments
                    .Where( a => a.Status != AppointmentStatus.Cancelled && a.Id != id )
                    .AnyAsync( a =>
                        dto.StartTime < a.EndTime &&
                        endTime > a.StartTime
                    );

                if( hasConflict )
                    return ServiceResult<AppointmentDTO>.Conflict( "Conflito de horário encontrado." );

                // step 5.5 - validate blocked times
                bool hasBlockedConflict = await _context.BlockedTimes
                    .AnyAsync( b =>
                        dto.StartTime < b.EndTime &&
                        endTime > b.StartTime
                    );

                if( hasBlockedConflict )
                    return ServiceResult<AppointmentDTO>.Conflict( "Horário bloqueado. Verifique a disponibilidade." );
            }

            // step 6 - calculate the totalPrice
            // Use the saves price if the service not changed, else, use the current price of the new service
            double servicePrice = appointment.ServiceTypeId == dto.ServiceTypeId ? appointment.ServicePrice : serviceType.Price;

            double totalPrice = servicePrice;

            foreach( var dtoAddOn in dto.AddOns ) {
                var serviceAddOn = serviceAddOns.First( sa => sa.Id == dtoAddOn.ServiceAddOnId );
                double addOnTotal = serviceAddOn.PricePerUnit * dtoAddOn.Quantity;
                totalPrice += addOnTotal;
            }

            totalPrice -= dto.Discount;

            // step 7 - update the appointment
            appointment.ServicePrice = servicePrice;
            appointment.TotalPrice = totalPrice;
            appointment.Discount = dto.Discount;
            appointment.StartTime = dto.StartTime;
            appointment.EndTime = endTime;
            appointment.Status = dto.Status;
            appointment.CancellationReason = dto.CancellationReason;
            appointment.CancellationNotes = dto.CancellationNotes;
            appointment.ServiceTypeId = dto.ServiceTypeId;
            appointment.UpdatedAt = DateTime.Now;

            // step 8 - delete old add-ons e save new add-ons
            var oldAddOns = await _context.AppointmentAddOns
                .Where( ao => ao.AppointmentId == id )
                .ToListAsync();

            _context.AppointmentAddOns.RemoveRange( oldAddOns );

            foreach( var dtoAddOn in dto.AddOns ) {
                var serviceAddOn = serviceAddOns.First( sa => sa.Id == dtoAddOn.ServiceAddOnId );
                var appointmentAddOn = new AppointmentAddOn {
                    AppointmentId = appointment.Id,
                    ServiceAddOnId = dtoAddOn.ServiceAddOnId,
                    Quantity = dtoAddOn.Quantity,
                    UnitPrice = serviceAddOn.PricePerUnit,
                    TotalPrice = serviceAddOn.PricePerUnit * dtoAddOn.Quantity
                };

                _context.AppointmentAddOns.Add( appointmentAddOn );
            }

            await _context.SaveChangesAsync();

            // step 8.5 - Notify the client by WhatsApp
            bool becameCancelled = dto.Status == AppointmentStatus.Cancelled
                && oldStatus != AppointmentStatus.Cancelled;

            if( becameCancelled ) {
                if( dto.CancellationReason != CancellationReason.NoShow ) {
                    await _whatsAppService.SendAppointmentCancelledAsync(
                        appointment.Client.Phone, appointment.Client.Name, oldStart, serviceType.Name );
                }

            } else if( needSlot && dto.StartTime != oldStart ) {
                await _whatsAppService.SendAppointmentRescheduledAsync(
                    appointment.Client.Phone, appointment.Client.Name, oldStart, appointment.StartTime, serviceType.Name );
            }

            // step 9 - return the AppointmentDTO
            return ServiceResult<AppointmentDTO>.Ok( new AppointmentDTO {
                Id = appointment.Id,
                ClientName = appointment.Client.Name,
                ServiceTypeName = serviceType.Name,
                ServicePrice = appointment.ServicePrice,
                Discount = appointment.Discount,
                TotalPrice = appointment.TotalPrice,
                Status = appointment.Status,
                CancellationReason = appointment.CancellationReason,
                CancellationNotes = appointment.CancellationNotes,
                StartTime = appointment.StartTime,
                EndTime = appointment.EndTime,
                AddOns = dto.AddOns.Select( dtoAddOn => {
                    var serviceAddOn = serviceAddOns.First( sa => sa.Id == dtoAddOn.ServiceAddOnId );
                    return new AppointmentAddOnItemDTO {
                        Name = serviceAddOn.Name,
                        Quantity = dtoAddOn.Quantity,
                        UnitPrice = serviceAddOn.PricePerUnit,
                        TotalPrice = serviceAddOn.PricePerUnit * dtoAddOn.Quantity
                    };
                } ).ToList()
            } );
        }

        public async Task<ServiceResult<bool>> DeleteAsync( int id ) {
            var appointment = await _context.Appointments.FindAsync( id );

            if( appointment == null )
                return ServiceResult<bool>.NotFound( "Agendamento não encontrado." );

            _context.Appointments.Remove( appointment );
            await _context.SaveChangesAsync();

            return ServiceResult<bool>.Ok( true );
        }

        public async Task<ServiceResult<List<AppointmentDTO>>> GetFilteredAsync(
            int? clientId,
            DateOnly? date,
            AppointmentStatus? status ) {

            var query = _context.Appointments
                .Include( a => a.Client )
                .Include( a => a.ServiceType )
                .Include( a => a.AddOns )
                    .ThenInclude( ao => ao.ServiceAddOn )
                .AsQueryable();

            if( clientId.HasValue )
                query = query.Where( a => a.ClientId == clientId.Value );

            if( date.HasValue )
                query = query.Where( a => DateOnly.FromDateTime( a.StartTime ) == date.Value );

            if( status.HasValue )
                query = query.Where( a => a.Status == status.Value );

            var appointments = await query
                .Select( a => new AppointmentDTO {
                    Id = a.Id,
                    ClientName = a.Client.Name,
                    ServiceTypeName = a.ServiceType.Name,
                    ServicePrice = a.ServiceType.Price,
                    Discount = a.Discount,
                    TotalPrice = a.TotalPrice,
                    Status = a.Status,
                    CancellationReason = a.CancellationReason,
                    CancellationNotes = a.CancellationNotes,
                    StartTime = a.StartTime,
                    EndTime = a.EndTime,
                    AddOns = a.AddOns
                        .Select( ao => new AppointmentAddOnItemDTO {
                            Name = ao.ServiceAddOn.Name,
                            Quantity = ao.Quantity,
                            UnitPrice = ao.UnitPrice,
                            TotalPrice = ao.TotalPrice
                        } ).ToList()
                } )
                .ToListAsync();

            return ServiceResult<List<AppointmentDTO>>.Ok( appointments );
        }

        public async Task<ServiceResult<RevenueDTO>> GetRevenueAsync(
            DateOnly startDate,
            DateOnly endDate,
            int? clientId,
            AppointmentStatus? status
            ) {

            var query = _context.Appointments
                .Include( a => a.Client )
                .Include( a => a.ServiceType )
                .Include( a => a.AddOns )
                    .ThenInclude( ao => ao.ServiceAddOn )
                .AsQueryable();

            if( clientId.HasValue )
                query = query.Where( a => a.Client.Id == clientId.Value );

            if( status.HasValue )
                query = query.Where( a => a.Status == status.Value );

            var appointments = await query
                .Where( a => DateOnly.FromDateTime( a.StartTime ) >= startDate && DateOnly.FromDateTime( a.StartTime ) <= endDate )
                .Select( a => new AppointmentDTO {
                    Id = a.Id,
                    ClientName = a.Client.Name,
                    ServiceTypeName = a.ServiceType.Name,
                    ServicePrice = a.ServicePrice,
                    Discount = a.Discount,
                    TotalPrice = a.TotalPrice,
                    Status = a.Status,
                    CancellationReason = a.CancellationReason,
                    CancellationNotes = a.CancellationNotes,
                    StartTime = a.StartTime,
                    EndTime = a.EndTime,
                    AddOns = a.AddOns
                        .Select( ao => new AppointmentAddOnItemDTO {
                            Name = ao.ServiceAddOn.Name,
                            Quantity = ao.Quantity,
                            UnitPrice = ao.UnitPrice,
                            TotalPrice = ao.TotalPrice
                        } ).ToList()
                } )
                .ToListAsync();

            return ServiceResult<RevenueDTO>.Ok( new RevenueDTO {
                StartDate = startDate,
                EndDate = endDate,
                TotalRevenue = appointments
                                .Where( a => a.Status == AppointmentStatus.Completed )
                                .Sum( a => a.TotalPrice ),
                TotalAppointments = appointments.Count,
                TotalCompleted = appointments.Count( a => a.Status == AppointmentStatus.Completed ),
                TotalCancelled = appointments.Count( a => a.Status == AppointmentStatus.Cancelled ),
                TotalScheduled = appointments.Count( a => a.Status == AppointmentStatus.Scheduled ),
                TotalConfirmed = appointments.Count( a => a.Status == AppointmentStatus.Confirmed ),
                Appointments = appointments
            } );
        }

        public async Task<ServiceResult<List<DayWorkloadDTO>>> GetMonthWorkloadAsync( int year, int month ) {

            const int workStartHour = 9;
            const int workEndHour = 18;
            const int workDayMinutes = ( workEndHour - workStartHour ) * 60; // 540 minutes

            var firstDay = new DateTime( year, month, 1 );
            var lastDay = firstDay.AddMonths( 1 ).AddDays( -1 );

            // take appointments of month (not cancelladed) 
            var appointments = await _context.Appointments
                .Where( a => a.StartTime >= firstDay && a.StartTime <= lastDay.AddDays( 1 ) )
                .Where( a => a.Status != AppointmentStatus.Cancelled )
                .ToListAsync();

            // take blocked of month
            var blockedTimes = await _context.BlockedTimes
                .Where( b => b.StartTime >= firstDay && b.StartTime <= lastDay.AddDays( 1 ) )
                .ToListAsync();

            var result = new List<DayWorkloadDTO>();

            for( var day = firstDay; day <= lastDay; day = day.AddDays( 1 ) ) {

                var workStart = day.AddHours( workStartHour );
                var workEnd = day.AddHours( workEndHour );

                // sum minutes occupied by appointments of the day
                int appointmentMinutes = appointments
                    .Where( a => a.StartTime.Date == day.Date )
                    .Sum( a => (int)( a.EndTime - a.StartTime ).TotalMinutes );

                // sum minutes occupied by blocked of the daya, limited by work window
                int blockedMinutes = 0;

                foreach( var b in blockedTimes.Where( b => b.StartTime.Date == day.Date ) ) {

                    var overlapStart = b.StartTime < workStart ? workStart : b.StartTime;
                    var overlapEnd = b.EndTime > workEnd ? workEnd : b.EndTime;

                    if( overlapEnd > overlapStart )
                        blockedMinutes += (int)( overlapEnd - overlapStart ).TotalMinutes;
                }

                int occupiedMinutes = appointmentMinutes + blockedMinutes;
                int availableMinutes = workDayMinutes - occupiedMinutes;

                result.Add( new DayWorkloadDTO {
                    Date = DateOnly.FromDateTime( day ),
                    OccupiedMinutes = occupiedMinutes,
                    AvailableMinutes = availableMinutes,
                    IsFull = availableMinutes < 30
                } );
            }

            return ServiceResult<List<DayWorkloadDTO>>.Ok( result );
        }
    }
}
